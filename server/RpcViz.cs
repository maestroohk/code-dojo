using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Google.Protobuf;
using Google.Protobuf.Reflection;

namespace CodeDojo;

/// <summary>
/// The visuals of the gRPC and GraphQL topic ("rpcviz" on a learn card), all computed for real:
///
///   wire       a .proto and a message as JSON: protoc (Grpc.Tools) compiles the .proto to descriptors, the message is
///              encoded field by field with Google.Protobuf's CodedOutputStream, and the bytes are then decoded again
///              (CodedInputStream) into segments: every tag, varint, length prefix and payload, with its field. Optional
///              "readAs" decodes the same bytes with another version of the schema (unknown fields, renamed fields).
///   timeline   a real gRPC call (unary, server, client or bidi streaming) between a grpc-dotnet client and server over
///              HTTP/2 on loopback, with an optional deadline and cancellation; both sides record what they saw and when.
///   resolvers  a real Hot Chocolate server over a SQLite database executes a GraphQL query; every resolver call and every
///              SQL command is recorded, once with naive per-parent resolvers (the N+1 problem) and once with DataLoaders.
/// </summary>
public static class RpcViz
{
    public static void Map(WebApplication app, CSharpRunner runner, JsonSerializerOptions json) =>
        app.MapPost("/api/rpcviz", async (JsonObject spec) => Results.Text((await Run(runner, spec)).ToJsonString(json), "application/json"));

    public static async Task<JsonObject> Run(CSharpRunner runner, JsonObject spec)
    {
        try
        {
            return (string?)spec["kind"] switch
            {
                "wire" => Wire(spec),
                "timeline" => await Probe(runner, spec, Timeline),
                "resolvers" => await Probe(runner, spec, Resolvers),
                var k => Fail($"unknown rpcviz kind \"{k}\" (wire, timeline or resolvers)"),
            };
        }
        catch (Exception e) { return Fail(e.Message); }
    }

    static JsonObject Fail(string message) => new() { ["error"] = message };

    /// <summary>dojo validate: every rpcviz card must run, and a wire card's bytes must decode back to what was encoded.</summary>
    public static async Task<List<string>> Validate(CSharpRunner runner, JsonObject step)
    {
        if (step["rpcviz"] is not JsonObject spec) return [];
        if ((string?)step["type"] != "learn") return ["\"rpcviz\" only works on learn cards"];
        var kind = (string?)spec["kind"];
        if (kind is not ("wire" or "timeline" or "resolvers")) return ["rpcviz: kind must be wire, timeline or resolvers"];
        if (kind == "wire" && (spec["proto"] is null || spec["type"] is null || spec["json"] is null)) return ["rpcviz wire: needs proto, type and json"];
        if (kind == "resolvers" && spec["query"] is null) return ["rpcviz resolvers: needs query"];
        var r = await Run(runner, (JsonObject)spec.DeepClone());
        if ((string?)r["error"] is { } err) return ["rpcviz " + kind + ": " + err];
        if (kind == "timeline" && (string?)spec["expect"] is { } expect && (string?)r["status"] != expect)
            return [$"rpcviz timeline: expected the call to end with {expect} but it ended with {r["status"]}"];
        return [];
    }

    // ---------------------------------------------------------------- wire format

    sealed record Seg(int Start, int End, string Role, int Field, string Name, string Path, int Wire, int Depth, string Value, string Note, bool Unknown = false);

    static readonly Dictionary<string, IReadOnlyList<FileDescriptor>> DescriptorCache = [];

    /// <summary>protoc --descriptor_set_out --include_imports, then Google.Protobuf builds real descriptors from it.</summary>
    static IReadOnlyList<FileDescriptor> Descriptors(JsonNode? proto)
    {
        var sources = CSharpRunner.ProtoSources(proto);
        if (sources.Count == 0) throw new InvalidOperationException("no .proto given");
        var key = string.Join("\u0001", sources.Select(s => s.Name + "\u0002" + s.Text));
        lock (DescriptorCache) if (DescriptorCache.TryGetValue(key, out var hit)) return hit;
        var work = Path.Combine(Path.GetTempPath(), "code-dojo", "protoviz-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(work);
        try
        {
            foreach (var (name, text) in sources) File.WriteAllText(Path.Combine(work, name), text);
            var set = Path.Combine(work, "set.pb");
            var (ok, output) = CSharpRunner.Protoc(work, sources.Select(s => s.Name), "--include_imports", "--descriptor_set_out=" + set);
            if (!ok) throw new InvalidOperationException("protoc: " + output.Replace(work.Replace('\\', '/') + "/", "").Replace(work + Path.DirectorySeparatorChar, ""));
            var parsed = FileDescriptorSet.Parser.ParseFrom(File.ReadAllBytes(set));
            var files = FileDescriptor.BuildFromByteStrings(parsed.File.Select(f => f.ToByteString()));
            lock (DescriptorCache) { if (DescriptorCache.Count > 64) DescriptorCache.Clear(); DescriptorCache[key] = files; }
            return files;
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    static MessageDescriptor FindMessage(IReadOnlyList<FileDescriptor> files, string name)
    {
        IEnumerable<MessageDescriptor> All(IEnumerable<MessageDescriptor> ms) => ms.SelectMany(m => All(m.NestedTypes).Prepend(m));
        var all = files.SelectMany(f => All(f.MessageTypes)).ToList();
        return all.FirstOrDefault(m => m.FullName == name) ?? all.FirstOrDefault(m => m.Name == name && !m.File.Package.StartsWith("google.protobuf"))
            ?? throw new InvalidOperationException($"no message named {name} in the .proto");
    }

    static JsonObject Wire(JsonObject spec)
    {
        var files = Descriptors(spec["proto"]);
        var type = FindMessage(files, (string?)spec["type"] ?? "");
        var jsonNode = spec["json"] is JsonValue v && v.TryGetValue<string>(out var text) ? JsonNode.Parse(text) : spec["json"];
        using var doc = JsonDocument.Parse(jsonNode?.ToJsonString() ?? "{}");
        var bytes = Encode(type, doc.RootElement, type.Name);
        var segs = new List<Seg>();
        Decode(bytes, 0, bytes.Length, type, type.Name, 0, segs);

        var result = new JsonObject
        {
            ["type"] = type.FullName,
            ["hex"] = Convert.ToHexString(bytes),
            ["size"] = bytes.Length,
            ["jsonSize"] = Encoding.UTF8.GetByteCount(doc.RootElement.GetRawText() is var raw ? JsonSerializer.Serialize(doc.RootElement) : raw),
            ["segments"] = Segs(segs),
            ["schema"] = Schema(type),
        };
        if (spec["readAs"] is JsonObject readAs)
        {
            var other = readAs["proto"] is null ? files : Descriptors(readAs["proto"]);
            var otherType = FindMessage(other, (string?)readAs["type"] ?? type.Name);
            var otherSegs = new List<Seg>();
            Decode(bytes, 0, bytes.Length, otherType, otherType.Name, 0, otherSegs);
            result["readAs"] = new JsonObject { ["type"] = otherType.FullName, ["segments"] = Segs(otherSegs), ["schema"] = Schema(otherType), ["label"] = (string?)readAs["label"] };
        }
        return result;
    }

    static JsonArray Segs(List<Seg> segs) => new(segs.OrderBy(s => s.Start).ThenBy(s => s.Depth).Select(s => (JsonNode)new JsonObject
    {
        ["start"] = s.Start, ["end"] = s.End, ["role"] = s.Role, ["field"] = s.Field, ["name"] = s.Name, ["path"] = s.Path,
        ["wire"] = s.Wire, ["depth"] = s.Depth, ["value"] = s.Value, ["note"] = s.Note, ["unknown"] = s.Unknown,
    }).ToArray());

    /// <summary>The message's fields as the card lists them: number, name, type, label.</summary>
    static JsonArray Schema(MessageDescriptor type) => new(type.Fields.InFieldNumberOrder().Select(f => (JsonNode)new JsonObject
    {
        ["number"] = f.FieldNumber, ["name"] = f.Name, ["type"] = TypeName(f),
        ["label"] = f.IsMap ? "map" : f.IsRepeated ? "repeated" : f.RealContainingOneof is { } o ? "oneof " + o.Name : f.HasPresence && f.FieldType != FieldType.Message ? "optional" : "",
    }).ToArray());

    static string TypeName(FieldDescriptor f) => f.IsMap
        ? $"map<{TypeName(f.MessageType.FindFieldByNumber(1))}, {TypeName(f.MessageType.FindFieldByNumber(2))}>"
        : f.FieldType switch
        {
            FieldType.Message or FieldType.Group => f.MessageType.FullName,
            FieldType.Enum => f.EnumType.FullName,
            var t => t.ToString().ToLowerInvariant(),
        };

    static int WireOf(FieldDescriptor f) => f.FieldType switch
    {
        FieldType.Double or FieldType.Fixed64 or FieldType.SFixed64 => 1,
        FieldType.Float or FieldType.Fixed32 or FieldType.SFixed32 => 5,
        FieldType.String or FieldType.Bytes or FieldType.Message => 2,
        _ => 0,
    };

    /// <summary>Encodes a JSON object (protobuf's JSON mapping: field names or json names, enums by name) with CodedOutputStream.</summary>
    static byte[] Encode(MessageDescriptor type, JsonElement obj, string path)
    {
        if (type.FullName == "google.protobuf.Timestamp" && obj.ValueKind == JsonValueKind.String)
        {
            var ts = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(DateTimeOffset.Parse(obj.GetString()!, System.Globalization.CultureInfo.InvariantCulture));
            return ts.ToByteArray();
        }
        if (type.FullName == "google.protobuf.Duration" && obj.ValueKind == JsonValueKind.String)
            return Google.Protobuf.JsonParser.Default.Parse<Google.Protobuf.WellKnownTypes.Duration>(JsonSerializer.Serialize(obj.GetString())).ToByteArray();
        if (type.File.Package == "google.protobuf" && type.Name.EndsWith("Value") && type.Fields.InFieldNumberOrder().Count == 1 && obj.ValueKind != JsonValueKind.Object)
        {
            // Wrappers (Int32Value, StringValue, ...) are written in JSON as their bare value.
            using var wrap = JsonDocument.Parse("{\"value\":" + obj.GetRawText() + "}");
            return Encode(type, wrap.RootElement, path);
        }
        if (obj.ValueKind != JsonValueKind.Object) throw new InvalidOperationException($"{path}: expected a JSON object for {type.Name}");

        var given = new List<(FieldDescriptor Field, JsonElement Value)>();
        foreach (var p in obj.EnumerateObject())
        {
            var f = type.Fields.InFieldNumberOrder().FirstOrDefault(x => x.Name == p.Name || x.JsonName == p.Name)
                ?? throw new InvalidOperationException($"{path}: {type.Name} has no field named \"{p.Name}\"");
            given.Add((f, p.Value));
        }
        foreach (var group in given.Where(g => g.Field.RealContainingOneof is not null).GroupBy(g => g.Field.RealContainingOneof.Name))
            if (group.Count() > 1) throw new InvalidOperationException($"{path}: only one field of oneof {group.Key} can be set ({string.Join(", ", group.Select(g => g.Field.Name))})");

        using var ms = new MemoryStream();
        var cos = new CodedOutputStream(ms, leaveOpen: true);
        foreach (var (f, value) in given.OrderBy(g => g.Field.FieldNumber))
        {
            var fpath = path + "." + f.Name;
            if (value.ValueKind == JsonValueKind.Null) continue;
            if (f.IsMap)
            {
                if (value.ValueKind != JsonValueKind.Object) throw new InvalidOperationException($"{fpath}: a map is a JSON object");
                foreach (var e in value.EnumerateObject())
                {
                    var keyField = f.MessageType.FindFieldByNumber(1);
                    var valField = f.MessageType.FindFieldByNumber(2);
                    using var entry = JsonDocument.Parse(new JsonObject { ["key"] = KeyNode(keyField, e.Name), ["value"] = JsonNode.Parse(e.Value.GetRawText()) }.ToJsonString());
                    var inner = Encode(f.MessageType, entry.RootElement, fpath + "[" + e.Name + "]");
                    cos.WriteTag(f.FieldNumber, WireFormat.WireType.LengthDelimited);
                    cos.WriteBytes(ByteString.CopyFrom(inner));
                }
                continue;
            }
            if (f.IsRepeated)
            {
                if (value.ValueKind != JsonValueKind.Array) throw new InvalidOperationException($"{fpath}: a repeated field is a JSON array");
                var items = value.EnumerateArray().ToList();
                if (items.Count == 0) continue;
                if (f.IsPacked && WireOf(f) != 2)
                {
                    using var pm = new MemoryStream();
                    var pc = new CodedOutputStream(pm, leaveOpen: true);
                    foreach (var item in items) WriteScalar(pc, f, item, fpath);
                    pc.Flush();
                    cos.WriteTag(f.FieldNumber, WireFormat.WireType.LengthDelimited);
                    cos.WriteBytes(ByteString.CopyFrom(pm.ToArray()));
                }
                else
                    for (var i = 0; i < items.Count; i++) WriteOne(cos, f, items[i], fpath + "[" + i + "]");
                continue;
            }
            // proto3 fields without presence are not written when they hold their default value.
            if (!f.HasPresence && IsDefault(f, value)) continue;
            WriteOne(cos, f, value, fpath);
        }
        cos.Flush();
        return ms.ToArray();
    }

    static JsonNode KeyNode(FieldDescriptor key, string text) => key.FieldType switch
    {
        FieldType.Bool => JsonValue.Create(text == "true"),
        FieldType.String => JsonValue.Create(text),
        _ => JsonValue.Create(long.Parse(text, System.Globalization.CultureInfo.InvariantCulture)),
    };

    static bool IsDefault(FieldDescriptor f, JsonElement v) => f.FieldType switch
    {
        FieldType.Message => false,
        FieldType.String => v.ValueKind == JsonValueKind.String && v.GetString() == "",
        FieldType.Bytes => v.ValueKind == JsonValueKind.String && v.GetString() == "",
        FieldType.Bool => v.ValueKind == JsonValueKind.False,
        FieldType.Enum => v.ValueKind == JsonValueKind.Number ? v.GetInt32() == 0 : f.EnumType.FindValueByName(v.GetString() ?? "")?.Number == 0,
        _ => v.ValueKind switch { JsonValueKind.Number => v.GetDouble() == 0, JsonValueKind.String => double.TryParse(v.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var d) && d == 0, _ => false },
    };

    static void WriteOne(CodedOutputStream cos, FieldDescriptor f, JsonElement value, string path)
    {
        if (f.FieldType == FieldType.Message)
        {
            var inner = Encode(f.MessageType, value, path);
            cos.WriteTag(f.FieldNumber, WireFormat.WireType.LengthDelimited);
            cos.WriteBytes(ByteString.CopyFrom(inner));
            return;
        }
        cos.WriteTag(f.FieldNumber, (WireFormat.WireType)WireOf(f));
        WriteScalar(cos, f, value, path);
    }

    static long Long(JsonElement v, string path) => v.ValueKind == JsonValueKind.String
        ? long.Parse(v.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
        : v.TryGetInt64(out var l) ? l : throw new InvalidOperationException($"{path}: {v.GetRawText()} is not a whole number");

    static ulong ULong(JsonElement v, string path) => v.ValueKind == JsonValueKind.String
        ? ulong.Parse(v.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
        : v.TryGetUInt64(out var l) ? l : throw new InvalidOperationException($"{path}: {v.GetRawText()} is not a whole number of 0 or more");

    static double Dbl(JsonElement v) => v.ValueKind == JsonValueKind.String ? double.Parse(v.GetString()!, System.Globalization.CultureInfo.InvariantCulture) : v.GetDouble();

    static void WriteScalar(CodedOutputStream cos, FieldDescriptor f, JsonElement v, string path)
    {
        switch (f.FieldType)
        {
            case FieldType.Int32: cos.WriteInt32(checked((int)Long(v, path))); break;
            case FieldType.Int64: cos.WriteInt64(Long(v, path)); break;
            case FieldType.UInt32: cos.WriteUInt32(checked((uint)ULong(v, path))); break;
            case FieldType.UInt64: cos.WriteUInt64(ULong(v, path)); break;
            case FieldType.SInt32: cos.WriteSInt32(checked((int)Long(v, path))); break;
            case FieldType.SInt64: cos.WriteSInt64(Long(v, path)); break;
            case FieldType.Fixed32: cos.WriteFixed32(checked((uint)ULong(v, path))); break;
            case FieldType.Fixed64: cos.WriteFixed64(ULong(v, path)); break;
            case FieldType.SFixed32: cos.WriteSFixed32(checked((int)Long(v, path))); break;
            case FieldType.SFixed64: cos.WriteSFixed64(Long(v, path)); break;
            case FieldType.Bool: cos.WriteBool(v.ValueKind == JsonValueKind.True); break;
            case FieldType.Float: cos.WriteFloat((float)Dbl(v)); break;
            case FieldType.Double: cos.WriteDouble(Dbl(v)); break;
            case FieldType.String: cos.WriteString(v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new InvalidOperationException($"{path}: expected a string")); break;
            case FieldType.Bytes: cos.WriteBytes(ByteString.FromBase64(v.GetString() ?? "")); break;
            case FieldType.Enum:
                var number = v.ValueKind == JsonValueKind.Number ? v.GetInt32()
                    : f.EnumType.FindValueByName(v.GetString() ?? "")?.Number ?? throw new InvalidOperationException($"{path}: {f.EnumType.Name} has no value {v.GetRawText()}");
                cos.WriteEnum(number);
                break;
            default: throw new InvalidOperationException($"{path}: {f.FieldType} is not supported here");
        }
    }

    /// <summary>
    /// Walks the bytes with CodedInputStream the way a parser does: read a tag, look the field up in this version of the
    /// schema, read its value by wire type. A field number the schema does not know is kept as an unknown field.
    /// </summary>
    static void Decode(byte[] data, int from, int to, MessageDescriptor? type, string path, int depth, List<Seg> segs)
    {
        var pos = from;
        while (pos < to)
        {
            var input = new CodedInputStream(data, pos, to - pos);
            var p0 = input.Position;
            var tag = input.ReadTag();
            var tagEnd = pos + (int)(input.Position - p0);
            var number = WireFormat.GetTagFieldNumber(tag);
            var wire = (int)WireFormat.GetTagWireType(tag);
            var f = type?.FindFieldByNumber(number);
            var unknown = type is not null && f is null;
            var name = f?.Name ?? (type is null ? "#" + number : "unknown field " + number);
            var fpath = path + "." + (f?.Name ?? number.ToString());
            segs.Add(new Seg(pos, tagEnd, "tag", number, name, fpath, wire, depth, $"field {number}, wire type {wire} ({WireName(wire)})",
                $"tag = (field_number << 3) | wire_type = ({number} << 3) | {wire} = {tag}, written as a varint", unknown));
            pos = tagEnd;
            switch (wire)
            {
                case 0:
                {
                    var vi = new CodedInputStream(data, pos, to - pos);
                    var v0 = vi.Position;
                    var raw = vi.ReadUInt64();
                    var end = pos + (int)(vi.Position - v0);
                    segs.Add(new Seg(pos, end, "varint", number, name, fpath, wire, depth, VarintValue(f, raw), VarintNote(f, raw, end - pos), unknown));
                    pos = end;
                    break;
                }
                case 1:
                    segs.Add(new Seg(pos, pos + 8, "fixed64", number, name, fpath, wire, depth, Fixed64Value(f, BitConverter.ToUInt64(data, pos)), "8 bytes, little-endian", unknown));
                    pos += 8;
                    break;
                case 5:
                    segs.Add(new Seg(pos, pos + 4, "fixed32", number, name, fpath, wire, depth, Fixed32Value(f, BitConverter.ToUInt32(data, pos)), "4 bytes, little-endian", unknown));
                    pos += 4;
                    break;
                case 2:
                {
                    var li = new CodedInputStream(data, pos, to - pos);
                    var l0 = li.Position;
                    var len = li.ReadLength();
                    var start = pos + (int)(li.Position - l0);
                    segs.Add(new Seg(pos, start, "len", number, name, fpath, wire, depth, $"{len} byte{(len == 1 ? "" : "s")} follow", "the length of the payload, as a varint", unknown));
                    var end = start + len;
                    if (f is { FieldType: FieldType.Message })
                    {
                        segs.Add(new Seg(start, end, "message", number, name, fpath, wire, depth, f.MessageType.Name, "an embedded message: the same encoding inside", unknown));
                        Decode(data, start, end, f.MessageType, fpath, depth + 1, segs);
                    }
                    else if (f is { FieldType: FieldType.String })
                        segs.Add(new Seg(start, end, "string", number, name, fpath, wire, depth, JsonSerializer.Serialize(Encoding.UTF8.GetString(data, start, len)), "UTF-8 bytes", unknown));
                    else if (f is { IsPacked: true, FieldType: not (FieldType.Bytes or FieldType.String or FieldType.Message) })
                    {
                        segs.Add(new Seg(start, end, "packed", number, name, fpath, wire, depth, "packed repeated " + f.FieldType.ToString().ToLowerInvariant(), "one length prefix, then the values back to back with no tags", unknown));
                        var p = start; var i = 0;
                        while (p < end)
                        {
                            var pi = new CodedInputStream(data, p, end - p);
                            var q0 = pi.Position;
                            var w = WireOf(f);
                            int size; string val;
                            if (w == 1) { val = Fixed64Value(f, BitConverter.ToUInt64(data, p)); size = 8; }
                            else if (w == 5) { val = Fixed32Value(f, BitConverter.ToUInt32(data, p)); size = 4; }
                            else { var raw = pi.ReadUInt64(); size = (int)(pi.Position - q0); val = VarintValue(f, raw); }
                            segs.Add(new Seg(p, p + size, w == 0 ? "varint" : w == 1 ? "fixed64" : "fixed32", number, name, $"{fpath}[{i}]", w, depth + 1, val, "", unknown));
                            p += size; i++;
                        }
                    }
                    else
                        segs.Add(new Seg(start, end, "bytes", number, name, fpath, wire, depth, f is null ? RawPreview(data, start, len) : Convert.ToBase64String(data, start, len),
                            f is null ? "a parser that does not know this field keeps the bytes as they are" : "raw bytes", unknown));
                    pos = end;
                    break;
                }
                default:
                    throw new InvalidOperationException($"wire type {wire} at byte {pos} is not used by proto3");
            }
        }
    }

    static string WireName(int wire) => wire switch { 0 => "VARINT", 1 => "I64", 2 => "LEN", 5 => "I32", 3 => "SGROUP", 4 => "EGROUP", _ => "?" };

    static string RawPreview(byte[] data, int start, int len)
    {
        var text = Encoding.UTF8.GetString(data, start, len);
        return text.All(c => !char.IsControl(c)) ? JsonSerializer.Serialize(text) + " (if it is text)" : Convert.ToHexString(data, start, Math.Min(len, 16)) + (len > 16 ? "..." : "");
    }

    static string VarintValue(FieldDescriptor? f, ulong raw) => f?.FieldType switch
    {
        FieldType.SInt32 or FieldType.SInt64 => ((long)(raw >> 1) ^ -(long)(raw & 1)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        FieldType.Int32 => ((int)raw).ToString(System.Globalization.CultureInfo.InvariantCulture),
        FieldType.Int64 => ((long)raw).ToString(System.Globalization.CultureInfo.InvariantCulture),
        FieldType.Bool => raw != 0 ? "true" : "false",
        FieldType.Enum => f.EnumType.FindValueByNumber((int)raw)?.Name is { } n ? $"{n} ({raw})" : $"{raw} (unknown enum value)",
        _ => raw.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    static string VarintNote(FieldDescriptor? f, ulong raw, int size)
    {
        var groups = size > 1 ? $"{size} bytes: 7 bits each, low groups first; the top bit says \"more follows\"" : "one byte: values below 128 fit in 7 bits";
        return f?.FieldType switch
        {
            FieldType.SInt32 or FieldType.SInt64 => $"ZigZag: {raw} on the wire decodes to {VarintValue(f, raw)}; {groups}",
            FieldType.Int32 or FieldType.Int64 when (long)raw < 0 => "a negative int32/int64 always takes 10 bytes: use sint32/sint64 for values that can be negative",
            _ => groups,
        };
    }

    static string Fixed64Value(FieldDescriptor? f, ulong raw) => f?.FieldType switch
    {
        FieldType.Double => BitConverter.Int64BitsToDouble((long)raw).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        FieldType.SFixed64 => ((long)raw).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => raw.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    static string Fixed32Value(FieldDescriptor? f, uint raw) => f?.FieldType switch
    {
        FieldType.Float => BitConverter.Int32BitsToSingle((int)raw).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        FieldType.SFixed32 => ((int)raw).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => raw.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    // ---------------------------------------------------------------- timeline and resolvers: real programs

    sealed record ProbeProgram(string Code, string? Proto, bool EfCore, string Framework);

    static readonly SemaphoreSlim ProbeGate = new(1, 1);
    static readonly Dictionary<string, Compiled> ProbeCache = [];
    static readonly Dictionary<string, JsonObject> ResultCache = [];

    /// <summary>Compiles a probe program once (kept for the server's lifetime) and runs it with the card's spec on stdin.</summary>
    static async Task<JsonObject> Probe(CSharpRunner runner, JsonObject spec, ProbeProgram probe)
    {
        var input = spec.ToJsonString();
        lock (ResultCache) if (ResultCache.TryGetValue(input, out var hit) && spec["fresh"] is null) return (JsonObject)hit.DeepClone();
        await ProbeGate.WaitAsync();
        try
        {
            if (!ProbeCache.TryGetValue(probe.Framework, out var program) || !File.Exists(program.Dll))
            {
                var (files, errors) = CSharpRunner.GenerateProto(probe.Proto is null ? null : JsonValue.Create(probe.Proto));
                if (errors.Count > 0) return Fail("protoc: " + errors[0].Message);
                var (compiled, diags) = runner.Compile(probe.Code, efCore: probe.EfCore, extra: files, rpc: probe.Framework);
                if (compiled is null) return Fail("the probe does not compile: " + string.Join("; ", diags.Where(d => d.Severity == "error").Take(3).Select(d => $"line {d.Line}: {d.Message}")));
                ProbeCache[probe.Framework] = program = compiled;
            }
            var run = await runner.Run(program, input, wallMs: 20_000, cpuMs: 12_000);
            var line = run.Stdout.Replace("\r\n", "\n").Split('\n').LastOrDefault(l => l.StartsWith("{\"dojo\":", StringComparison.Ordinal));
            if (line is null) return Fail(run.TimedOut ? "the run took too long" : "the run failed: " + (run.Stderr.Length > 0 ? run.Stderr.Split('\n')[0] : run.Stdout.Split('\n').FirstOrDefault()));
            var result = JsonNode.Parse(line)!["dojo"]!.AsObject();
            result = (JsonObject)result.DeepClone();
            lock (ResultCache) { if (ResultCache.Count > 200) ResultCache.Clear(); ResultCache[input] = (JsonObject)result.DeepClone(); }
            return result;
        }
        finally { ProbeGate.Release(); }
    }

    const string TimelineProto = """
        syntax = "proto3";
        package dojo.viz.v1;
        option csharp_namespace = "DojoViz";
        service Quotes {
          rpc GetQuote (QuoteRequest) returns (Quote);
          rpc WatchQuotes (QuoteRequest) returns (stream Quote);
          rpc UploadTrades (stream Quote) returns (Summary);
          rpc Chat (stream Quote) returns (stream Quote);
        }
        message QuoteRequest { string symbol = 1; int32 count = 2; }
        message Quote { string symbol = 1; int64 price_cents = 2; int32 seq = 3; }
        message Summary { int32 count = 1; int64 total_cents = 2; }
        """;

    /// <summary>
    /// A real gRPC call: Kestrel (HTTP/2, loopback) and a GrpcChannel in one process, so both sides share one clock.
    /// Spec: mode (unary, server, client, bidi), messages, serverDelayMs (before each reply), clientDelayMs (between client
    /// messages), deadlineMs, cancelAfterMs, honorCancellation (the server stops when its token fires), failAt (the server
    /// throws this status before reply n), failCode.
    /// </summary>
    static readonly ProbeProgram Timeline = new("""
        using System.Collections.Concurrent;
        using System.Diagnostics;
        using System.Text.Json;
        using DojoViz;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;
        using Microsoft.AspNetCore.Server.Kestrel.Core;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;
        using Microsoft.Extensions.Logging;

        var spec = JsonDocument.Parse(Console.In.ReadToEnd()).RootElement;
        int Int(string n, int d) => spec.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : d;
        bool Bool(string n, bool d) => spec.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.True : d;
        string Str(string n, string d) => spec.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : d;
        var mode = Str("mode", "unary");
        Viz.Messages = Math.Clamp(Int("messages", 3), 1, 8);
        Viz.ServerDelay = Math.Clamp(Int("serverDelayMs", 40), 0, 1500);
        Viz.ClientDelay = Math.Clamp(Int("clientDelayMs", 40), 0, 1500);
        Viz.Honor = Bool("honorCancellation", true);
        Viz.FailAt = Int("failAt", 0);
        Viz.FailCode = System.Enum.TryParse<StatusCode>(Str("failCode", "Unavailable"), true, out var fc) ? fc : StatusCode.Unavailable;
        var deadlineMs = Int("deadlineMs", 0);
        var cancelAfter = Int("cancelAfterMs", 0);

        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, 0, l => l.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        var app = builder.Build();
        app.MapGrpcService<QuotesService>();
        await app.StartAsync();
        var address = app.Urls.First();

        using var channel = GrpcChannel.ForAddress(address);
        var client = new Quotes.QuotesClient(channel);
        await client.GetQuoteAsync(new QuoteRequest { Symbol = "WARMUP" });   // the first call pays for connecting and JIT
        Viz.Events.Clear();
        Viz.Clock.Restart();

        using var cts = new CancellationTokenSource();
        if (cancelAfter > 0) cts.CancelAfter(cancelAfter);
        DateTime? deadline = deadlineMs > 0 ? DateTime.UtcNow.AddMilliseconds(deadlineMs) : null;
        var path = mode switch { "server" => "WatchQuotes", "client" => "UploadTrades", "bidi" => "Chat", _ => "GetQuote" };
        Viz.Log("client", "start", $"HEADERS  :method POST  :path /dojo.viz.v1.Quotes/{path}" + (deadlineMs > 0 ? $"  grpc-timeout {deadlineMs}m" : ""));
        var status = "OK"; var detail = "";
        try
        {
            switch (mode)
            {
                case "server":
                {
                    using var call = client.WatchQuotes(new QuoteRequest { Symbol = "CTSO", Count = Viz.Messages }, deadline: deadline, cancellationToken: cts.Token);
                    Viz.Log("client", "send", "DATA  QuoteRequest{symbol: CTSO}  END_STREAM", 0);
                    await call.ResponseHeadersAsync; Viz.Log("client", "headers", "HEADERS  :status 200  content-type application/grpc");
                    await foreach (var q in call.ResponseStream.ReadAllAsync(cts.Token)) Viz.Log("client", "recv", $"DATA  Quote #{q.Seq} {q.PriceCents}", q.Seq);
                    break;
                }
                case "client":
                {
                    using var call = client.UploadTrades(deadline: deadline, cancellationToken: cts.Token);
                    for (var i = 1; i <= Viz.Messages; i++)
                    {
                        await call.RequestStream.WriteAsync(new Quote { Symbol = "CTSO", PriceCents = 1000 + i, Seq = i });
                        Viz.Log("client", "send", $"DATA  Quote #{i}", i);
                        if (i < Viz.Messages) await Task.Delay(Viz.ClientDelay, cts.Token);
                    }
                    await call.RequestStream.CompleteAsync(); Viz.Log("client", "halfclose", "END_STREAM: no more requests");
                    var s = await call; Viz.Log("client", "recv", $"DATA  Summary{{count: {s.Count}}}", 0);
                    break;
                }
                case "bidi":
                {
                    using var call = client.Chat(deadline: deadline, cancellationToken: cts.Token);
                    var reader = Task.Run(async () => { await foreach (var q in call.ResponseStream.ReadAllAsync(cts.Token)) Viz.Log("client", "recv", $"DATA  Quote #{q.Seq} (reply)", q.Seq); });
                    for (var i = 1; i <= Viz.Messages; i++)
                    {
                        await call.RequestStream.WriteAsync(new Quote { Symbol = "CTSO", PriceCents = 1000 + i, Seq = i });
                        Viz.Log("client", "send", $"DATA  Quote #{i}", i);
                        if (i < Viz.Messages) await Task.Delay(Viz.ClientDelay, cts.Token);
                    }
                    await call.RequestStream.CompleteAsync(); Viz.Log("client", "halfclose", "END_STREAM: no more requests");
                    await reader;
                    break;
                }
                default:
                {
                    using var call = client.GetQuoteAsync(new QuoteRequest { Symbol = "CTSO" }, deadline: deadline, cancellationToken: cts.Token);
                    Viz.Log("client", "send", "DATA  QuoteRequest{symbol: CTSO}  END_STREAM", 1);
                    var q = await call; Viz.Log("client", "recv", $"DATA  Quote {q.PriceCents}", 1);
                    break;
                }
            }
            Viz.Log("client", "status", "trailers  grpc-status 0 (OK)");
        }
        catch (RpcException e)
        {
            status = e.StatusCode.ToString(); detail = e.Status.Detail;
            Viz.Log("client", "status", $"RpcException  {e.StatusCode}" + (detail.Length > 0 ? $": {detail}" : ""));
        }
        catch (OperationCanceledException)
        {
            status = "Cancelled";
            Viz.Log("client", "status", "cancelled while reading");
        }
        var clientEnd = Viz.Clock.Elapsed.TotalMilliseconds;
        // Give the server time to notice and finish, so the timeline shows what it did after the client gave up.
        var until = Environment.TickCount64 + 2500;
        while (!Viz.ServerDone && Environment.TickCount64 < until) await Task.Delay(10);
        await app.StopAsync(TimeSpan.FromMilliseconds(300));
        var result = new { dojo = new { mode, status, detail, deadlineMs, cancelAfterMs = cancelAfter, clientEndMs = Math.Round(clientEnd, 1),
            serverEndMs = Viz.ServerEnd, events = Viz.Events.ToArray().OrderBy(e => e.t) } };
        Console.WriteLine(JsonSerializer.Serialize(result));

        record VizEvent(double t, string side, string kind, string text, int seq);

        static class Viz
        {
            public static readonly Stopwatch Clock = Stopwatch.StartNew();
            public static readonly ConcurrentQueue<VizEvent> Events = new();
            public static int Messages, ServerDelay, ClientDelay, FailAt;
            public static bool Honor;
            public static StatusCode FailCode;
            public static volatile bool ServerDone;
            public static double ServerEnd;
            public static void Log(string side, string kind, string text, int seq = 0) =>
                Events.Enqueue(new VizEvent(Math.Round(Clock.Elapsed.TotalMilliseconds, 1), side, kind, text, seq));
        }

        class QuotesService : Quotes.QuotesBase
        {
            static void Arrived(ServerCallContext c, string what)
            {
                Viz.ServerDone = false;
                var timeout = c.RequestHeaders.GetValue("grpc-timeout");
                Viz.Log("server", "start", $"{what} called" + (c.Deadline < DateTime.MaxValue ? $"  context.Deadline in {Math.Max(0, (c.Deadline - DateTime.UtcNow).TotalMilliseconds):0} ms" : "  no deadline"));
                c.CancellationToken.Register(() => Viz.Log("server", "cancel", c.Deadline < DateTime.UtcNow.AddMilliseconds(5) ? "context.CancellationToken fired: deadline passed" : "context.CancellationToken fired: the client cancelled (RST_STREAM)"));
            }

            static async Task Work(ServerCallContext c, int seq)
            {
                if (Viz.FailAt == seq)
                {
                    Viz.Log("server", "fail", $"throws RpcException({Viz.FailCode})", seq);
                    throw new RpcException(new Status(Viz.FailCode, "quote feed unavailable"));
                }
                Viz.Log("server", "work", $"working on reply #{seq} ({Viz.ServerDelay} ms)", seq);
                await Task.Delay(Viz.ServerDelay, Viz.Honor ? c.CancellationToken : CancellationToken.None);
            }

            static T Done<T>(T value, string text) { Viz.Log("server", "status", text); Viz.ServerEnd = Math.Round(Viz.Clock.Elapsed.TotalMilliseconds, 1); Viz.ServerDone = true; return value; }

            static Exception Stopped(ServerCallContext c, Exception e)
            {
                Viz.ServerEnd = Math.Round(Viz.Clock.Elapsed.TotalMilliseconds, 1); Viz.ServerDone = true;
                Viz.Log("server", "status", e is RpcException r ? $"returns {r.StatusCode}" : "stops: " + e.GetType().Name);
                return e;
            }

            public override async Task<Quote> GetQuote(QuoteRequest r, ServerCallContext c)
            {
                if (r.Symbol == "WARMUP") return new Quote();
                Arrived(c, "GetQuote");
                Viz.Log("server", "recv", "DATA  QuoteRequest", 1);
                try { await Work(c, 1); } catch (Exception e) { throw Stopped(c, e); }
                Viz.Log("server", "send", "DATA  Quote", 1);
                return Done(new Quote { Symbol = r.Symbol, PriceCents = 4250, Seq = 1 }, "trailers  grpc-status 0");
            }

            public override async Task WatchQuotes(QuoteRequest r, IServerStreamWriter<Quote> w, ServerCallContext c)
            {
                Arrived(c, "WatchQuotes");
                Viz.Log("server", "recv", "DATA  QuoteRequest", 0);
                try
                {
                    for (var i = 1; i <= Viz.Messages; i++)
                    {
                        await Work(c, i);
                        await w.WriteAsync(new Quote { Symbol = r.Symbol, PriceCents = 4200 + i, Seq = i });
                        Viz.Log("server", "send", $"DATA  Quote #{i}", i);
                    }
                }
                catch (Exception e) { throw Stopped(c, e); }
                Done(0, "trailers  grpc-status 0");
            }

            public override async Task<Summary> UploadTrades(IAsyncStreamReader<Quote> s, ServerCallContext c)
            {
                Arrived(c, "UploadTrades");
                var n = 0; long total = 0;
                try
                {
                    await foreach (var q in s.ReadAllAsync(c.CancellationToken))
                    {
                        n++; total += q.PriceCents;
                        Viz.Log("server", "recv", $"DATA  Quote #{q.Seq}", q.Seq);
                        if (Viz.FailAt == q.Seq) await Work(c, q.Seq);
                    }
                    Viz.Log("server", "recv", "END_STREAM: the client is done");
                    await Work(c, 0);
                }
                catch (Exception e) { throw Stopped(c, e); }
                Viz.Log("server", "send", $"DATA  Summary{{count: {n}}}", 0);
                return Done(new Summary { Count = n, TotalCents = total }, "trailers  grpc-status 0");
            }

            public override async Task Chat(IAsyncStreamReader<Quote> s, IServerStreamWriter<Quote> w, ServerCallContext c)
            {
                Arrived(c, "Chat");
                try
                {
                    await foreach (var q in s.ReadAllAsync(c.CancellationToken))
                    {
                        Viz.Log("server", "recv", $"DATA  Quote #{q.Seq}", q.Seq);
                        await Work(c, q.Seq);
                        await w.WriteAsync(new Quote { Symbol = q.Symbol, PriceCents = q.PriceCents + 1, Seq = q.Seq });
                        Viz.Log("server", "send", $"DATA  Quote #{q.Seq} (reply)", q.Seq);
                    }
                    Viz.Log("server", "recv", "END_STREAM: the client is done");
                }
                catch (Exception e) { throw Stopped(c, e); }
                Done(0, "trailers  grpc-status 0");
            }
        }
        """, TimelineProto, false, "web+grpc");

    /// <summary>
    /// A real Hot Chocolate server over an in-memory SQLite library database. Spec: query (GraphQL), mode ("naive": each
    /// resolver runs its own SELECT per parent; "dataloader": resolvers ask DataLoaders, which batch keys into one SELECT ...
    /// IN (...)), variables. Every resolver call and every SQL command comes back with its time and the path that caused it.
    /// </summary>
    static readonly ProbeProgram Resolvers = new("""
        using System.Collections.Concurrent;
        using System.Diagnostics;
        using System.Text.Json;
        using HotChocolate.Resolvers;
        using Microsoft.Extensions.DependencyInjection;

        var spec = JsonDocument.Parse(Console.In.ReadToEnd()).RootElement;
        var query = spec.TryGetProperty("query", out var qv) ? (qv.ValueKind == JsonValueKind.Array ? string.Join("\n", qv.EnumerateArray().Select(x => x.GetString())) : qv.GetString() ?? "") : "";
        Lib.Batched = spec.TryGetProperty("mode", out var mv) && mv.GetString() == "dataloader";
        Lib.Open();

        var services = new ServiceCollection();
        services.AddGraphQLServer()
            .ModifyRequestOptions(o => o.IncludeExceptionDetails = true)
            .AddQueryType<Query>()
            .AddDataLoader<BooksByAuthor>()
            .AddDataLoader<ReviewsByBook>()
            .AddDataLoader<AuthorById>()
            .UseField(next => async ctx =>
            {
                var leaf = ctx.Selection.Type.IsLeafType() || ctx.Selection.Type.NamedType().IsLeafType();
                var path = ctx.Path.ToString();
                var start = Lib.Clock.Elapsed.TotalMilliseconds;
                Lib.Current.Value = path;
                await next(ctx);
                Lib.Fields.Enqueue(new FieldCall(path, ctx.Selection.Field.Coordinate.ToString(), leaf, Math.Round(start, 2), Math.Round(Lib.Clock.Elapsed.TotalMilliseconds, 2)));
            });
        var executor = await services.AddGraphQLServer().BuildRequestExecutorAsync();
        await executor.ExecuteAsync(query);   // build the schema and JIT every resolver once before the clock starts
        Lib.Reset();
        var result = await executor.ExecuteAsync(query);
        var json = result.ToJson();
        Console.WriteLine(JsonSerializer.Serialize(new { dojo = new {
            mode = Lib.Batched ? "dataloader" : "naive",
            result = JsonDocument.Parse(json).RootElement,
            fields = Lib.Fields.ToArray().OrderBy(f => f.start),
            sql = Lib.Sql.ToArray().OrderBy(s => s.start),
            totalMs = Math.Round(Lib.Clock.Elapsed.TotalMilliseconds, 2) } }));

        record FieldCall(string path, string coord, bool trivial, double start, double end);
        record SqlCall(int id, string text, string by, int keys, double start, double end);

        static class Lib
        {
            public static bool Batched;
            public static Microsoft.Data.Sqlite.SqliteConnection Db = null!;
            public static readonly Stopwatch Clock = Stopwatch.StartNew();
            public static readonly ConcurrentQueue<FieldCall> Fields = new();
            public static readonly ConcurrentQueue<SqlCall> Sql = new();
            public static readonly AsyncLocal<string> Current = new();
            static int _ids;
            static readonly SemaphoreSlim Gate = new(1, 1);

            public static void Reset() { Fields.Clear(); Sql.Clear(); _ids = 0; Clock.Restart(); }

            public static void Open()
            {
                Db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
                Db.Open();
                Exec("CREATE TABLE authors (id INTEGER PRIMARY KEY, name TEXT NOT NULL)");
                Exec("CREATE TABLE books (id INTEGER PRIMARY KEY, author_id INTEGER NOT NULL, title TEXT NOT NULL)");
                Exec("CREATE TABLE reviews (id INTEGER PRIMARY KEY, book_id INTEGER NOT NULL, stars INTEGER NOT NULL)");
                Exec("CREATE INDEX ix_books_author ON books(author_id); CREATE INDEX ix_reviews_book ON reviews(book_id)");
                (string Name, string[] Books)[] shelf =
                [
                    ("Ursula K. Le Guin", ["The Dispossessed", "The Left Hand of Darkness", "The Lathe of Heaven"]),
                    ("Octavia E. Butler", ["Kindred", "Parable of the Sower", "Dawn"]),
                    ("Ted Chiang", ["Exhalation", "Stories of Your Life and Others", "The Lifecycle of Software Objects"]),
                    ("N. K. Jemisin", ["The Fifth Season", "The Obelisk Gate", "The Stone Sky"]),
                    ("Iain M. Banks", ["The Player of Games", "Use of Weapons", "Excession"]),
                    ("Ann Leckie", ["Ancillary Justice", "Ancillary Sword", "Ancillary Mercy"]),
                ];
                var book = 0; var review = 0;
                for (var a = 1; a <= shelf.Length; a++)
                {
                    Exec($"INSERT INTO authors VALUES ({a}, '{shelf[a - 1].Name}')");
                    foreach (var title in shelf[a - 1].Books)
                    {
                        book++;
                        Exec($"INSERT INTO books VALUES ({book}, {a}, '{title}')");
                        for (var r = 0; r < 2; r++) { review++; Exec($"INSERT INTO reviews VALUES ({review}, {book}, {1 + (review * 3) % 5})"); }
                    }
                }
            }

            static void Exec(string sql) { using var c = Db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }

            /// <summary>Every query the resolvers run goes through here: one row in the SQL log, with the path that asked.</summary>
            public static async Task<List<T>> Query<T>(string sql, Func<Microsoft.Data.Sqlite.SqliteDataReader, T> map, string by, int keys)
            {
                await Gate.WaitAsync();   // one SQLite connection: commands run one at a time, as on a real pooled connection
                try
                {
                    var start = Clock.Elapsed.TotalMilliseconds;
                    using var c = Db.CreateCommand(); c.CommandText = sql;
                    using var r = await c.ExecuteReaderAsync();
                    var list = new List<T>();
                    while (await r.ReadAsync()) list.Add(map(r));
                    Sql.Enqueue(new SqlCall(Interlocked.Increment(ref _ids), sql, by, keys, Math.Round(start, 2), Math.Round(Clock.Elapsed.TotalMilliseconds, 2)));
                    return list;
                }
                finally { Gate.Release(); }
            }
        }

        public class Query
        {
            public Task<List<Author>> GetAuthors(int first = 3) =>
                Lib.Query($"SELECT id, name FROM authors ORDER BY id LIMIT {Math.Clamp(first, 0, 6)}", r => new Author(r.GetInt32(0), r.GetString(1)), Lib.Current.Value ?? "authors", 0);

            public async Task<Book?> GetBook(int id) =>
                (await Lib.Query($"SELECT id, author_id, title FROM books WHERE id = {id}", r => new Book(r.GetInt32(0), r.GetInt32(1), r.GetString(2)), Lib.Current.Value ?? "book", 1)).FirstOrDefault();
        }

        public record Author(int Id, string Name)
        {
            public async Task<IReadOnlyList<Book>> GetBooks(BooksByAuthor loader) => Lib.Batched
                ? await loader.LoadAsync(Id) ?? []
                : await Lib.Query($"SELECT id, author_id, title FROM books WHERE author_id = {Id}", r => new Book(r.GetInt32(0), r.GetInt32(1), r.GetString(2)), Lib.Current.Value ?? "", 1);
        }

        public record Book(int Id, [property: GraphQLIgnore] int AuthorId, string Title)
        {
            public async Task<IReadOnlyList<Review>> GetReviews(ReviewsByBook loader) => Lib.Batched
                ? await loader.LoadAsync(Id) ?? []
                : await Lib.Query($"SELECT id, book_id, stars FROM reviews WHERE book_id = {Id}", r => new Review(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), Lib.Current.Value ?? "", 1);

            public async Task<Author?> GetAuthor(AuthorById loader) => Lib.Batched
                ? await loader.LoadAsync(AuthorId)
                : (await Lib.Query($"SELECT id, name FROM authors WHERE id = {AuthorId}", r => new Author(r.GetInt32(0), r.GetString(1)), Lib.Current.Value ?? "", 1)).FirstOrDefault();
        }

        public record Review(int Id, [property: GraphQLIgnore] int BookId, int Stars);

        public sealed class BooksByAuthor(IBatchScheduler scheduler, DataLoaderOptions options) : GroupedDataLoader<int, Book>(scheduler, options)
        {
            protected override async Task<ILookup<int, Book>> LoadGroupedBatchAsync(IReadOnlyList<int> keys, CancellationToken ct) =>
                (await Lib.Query($"SELECT id, author_id, title FROM books WHERE author_id IN ({string.Join(", ", keys)})", r => new Book(r.GetInt32(0), r.GetInt32(1), r.GetString(2)), "BooksByAuthor DataLoader", keys.Count))
                .ToLookup(b => b.AuthorId);
        }

        public sealed class ReviewsByBook(IBatchScheduler scheduler, DataLoaderOptions options) : GroupedDataLoader<int, Review>(scheduler, options)
        {
            protected override async Task<ILookup<int, Review>> LoadGroupedBatchAsync(IReadOnlyList<int> keys, CancellationToken ct) =>
                (await Lib.Query($"SELECT id, book_id, stars FROM reviews WHERE book_id IN ({string.Join(", ", keys)})", r => new Review(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), "ReviewsByBook DataLoader", keys.Count))
                .ToLookup(r => r.BookId);
        }

        public sealed class AuthorById(IBatchScheduler scheduler, DataLoaderOptions options) : BatchDataLoader<int, Author>(scheduler, options)
        {
            protected override async Task<IReadOnlyDictionary<int, Author>> LoadBatchAsync(IReadOnlyList<int> keys, CancellationToken ct) =>
                (await Lib.Query($"SELECT id, name FROM authors WHERE id IN ({string.Join(", ", keys)})", r => new Author(r.GetInt32(0), r.GetString(1)), "AuthorById DataLoader", keys.Count))
                .ToDictionary(a => a.Id);
        }
        """, null, true, "graphql");
}
