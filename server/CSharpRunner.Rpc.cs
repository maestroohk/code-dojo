using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeDojo;

/// <summary>
/// gRPC and GraphQL for learner programs ("framework": "web+grpc", "web+graphql", "grpc", ...). The server restores
/// grpc-dotnet (server, client, reflection, health checks, gRPC-Web, Grpc.StatusProto), JSON transcoding and Hot Chocolate
/// as packages it never compiles against; its build copies their runtime files into rpclibs/ (CodeDojo.csproj), and they
/// are copied once into a cache folder keyed by their versions and loaded from there by a resolver, like OpenTelemetry.
///
/// A step's "proto" (one file as lines, or { "name.proto": lines }) is compiled by the real protoc with the real
/// grpc_csharp_plugin from Grpc.Tools, with the well-known types and google/api/annotations.proto on the include path,
/// exactly as the Grpc.Tools MSBuild targets do in a project; the generated messages, service base classes and clients are
/// compiled beside the learner's code. Output is cached by the proto text, so a second check does not run protoc again.
///
/// gRPC web steps run on real Kestrel over HTTP/2 without TLS (prior knowledge, h2c): the support code sets
/// Kestrel:EndpointDefaults:Protocols to Http2 before the host is built, and the tests' HttpClient speaks HTTP/2 too, so a
/// GrpcChannel on the same address is a real gRPC client over a real HTTP/2 connection (headers, trailers, grpc-timeout).
/// </summary>
public sealed partial class CSharpRunner
{
    readonly Lazy<RpcLib> _rpc = new(RpcLib.Prepare, LazyThreadSafetyMode.ExecutionAndPublication);

    static bool HasPart(string? framework, string part) =>
        (framework ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(part, StringComparer.OrdinalIgnoreCase);

    /// <summary>Does a step's "framework" ask for grpc-dotnet ("grpc", "web+grpc")?</summary>
    public static bool HasGrpc(string? framework) => HasPart(framework, "grpc");

    /// <summary>Does a step's "framework" ask for Hot Chocolate ("graphql", "web+graphql")?</summary>
    public static bool HasGraphQL(string? framework) => HasPart(framework, "graphql");

    public static bool HasRpc(string? framework) => HasGrpc(framework) || HasGraphQL(framework);

    sealed class RpcLib
    {
        public required List<MetadataReference> Refs { get; init; }
        public required string Dir { get; init; }
        public required string Tools { get; init; }
        public required SyntaxTree Support { get; init; }
        public required SyntaxTree Grpc { get; init; }
        public required SyntaxTree GraphQL { get; init; }

        public static string Locate()
        {
            static bool Has(string d) => Directory.Exists(d) && File.Exists(Path.Combine(d, "Grpc.AspNetCore.Server.dll"));
            var here = Path.Combine(AppContext.BaseDirectory, "rpclibs");
            if (Has(here)) return here;
            var built = typeof(CSharpRunner).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "DojoRpcLibs")?.Value;
            if (built is { Length: > 0 } && Has(built)) return built;
            throw new InvalidOperationException("The gRPC and GraphQL libraries are missing: build the server (dotnet build server) so rpclibs/ is created next to it.");
        }

        public static RpcLib Prepare()
        {
            var src = Locate();
            var files = Directory.GetFiles(src, "*.dll").Order(StringComparer.OrdinalIgnoreCase).ToList();
            var key = string.Join("|", files.Select(f => { var i = new FileInfo(f); return $"{i.Name}:{i.Length}:{i.LastWriteTimeUtc.Ticks}"; }));
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12].ToLowerInvariant();
            var dir = Path.Combine(Path.GetTempPath(), "code-dojo", "rpc-" + hash);
            var ready = Path.Combine(dir, ".ready");
            if (File.Exists(ready) && files.Any(f => !File.Exists(Path.Combine(dir, Path.GetFileName(f)))))
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            if (!File.Exists(ready))
            {
                var staging = dir + "-" + Guid.NewGuid().ToString("N")[..8];
                Directory.CreateDirectory(staging);
                foreach (var f in files) File.Copy(f, Path.Combine(staging, Path.GetFileName(f)), true);
                File.WriteAllText(Path.Combine(staging, ".ready"), key);
                try { Directory.Move(staging, dir); }
                catch (IOException) { try { Directory.Delete(staging, true); } catch { } }
                if (!File.Exists(ready)) throw new InvalidOperationException("could not prepare the gRPC/GraphQL library folder " + dir);
            }
            return new RpcLib
            {
                Dir = dir,
                Tools = src,
                Refs = files.Select(f => (MetadataReference)MetadataReference.CreateFromFile(Path.Combine(dir, Path.GetFileName(f)))).ToList(),
                Support = CSharpSyntaxTree.ParseText(RpcSupportSource, Parse, path: "DojoRpc.cs", encoding: Encoding.UTF8),
                Grpc = CSharpSyntaxTree.ParseText(GrpcSupportSource, Parse, path: "DojoGrpc.cs", encoding: Encoding.UTF8),
                GraphQL = CSharpSyntaxTree.ParseText(GraphQLSupportSource, Parse, path: "DojoGraphQL.cs", encoding: Encoding.UTF8),
            };
        }
    }

    /// <summary>The folder protoc, the plugin and the include files live in (rpclibs/ beside the server).</summary>
    public static string RpcToolsDir => RpcLib.Locate();

    /// <summary>Adds the RPC libraries' folder to a runtimeconfig the other branches of Compile wrote.</summary>
    string WithRpcDir(string runtimeConfig, string rpcDir)
    {
        var node = JsonNode.Parse(runtimeConfig)!.AsObject();
        var opts = node["runtimeOptions"]!.AsObject();
        // A plain console program only names Microsoft.NETCore.App: the libraries need ASP.NET Core's shared framework too.
        if (opts["framework"] is JsonObject single)
        {
            opts.Remove("framework");
            opts["frameworks"] = new JsonArray(single, new JsonObject { ["name"] = "Microsoft.AspNetCore.App", ["version"] = _webDirVersion });
        }
        var props = opts["configProperties"] as JsonObject ?? new JsonObject();
        props["Dojo.RpcDir"] = rpcDir;
        opts["configProperties"] = props;
        return node.ToJsonString();
    }

    /// <summary>
    /// Run the real protoc (and grpc_csharp_plugin) on a step's "proto": a string or lines (saved as service.proto) or an
    /// object of file name to text. Returns the generated C# files, or the errors protoc printed.
    /// </summary>
    public static (List<(string Path, string Text)> Files, List<Diag> Errors) GenerateProto(JsonNode? proto)
    {
        var sources = ProtoSources(proto);
        if (sources.Count == 0) return ([], []);
        var key = string.Join("\u0001", sources.Select(s => s.Name + "\u0002" + s.Text));
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("v1" + key)))[..16].ToLowerInvariant();
        var cache = Path.Combine(Path.GetTempPath(), "code-dojo", "protoc-" + hash);
        var outDir = Path.Combine(cache, "out");
        if (File.Exists(Path.Combine(cache, ".ready")))
            return (Directory.GetFiles(outDir, "*.cs").Order(StringComparer.Ordinal).Select(f => ("gen/" + Path.GetFileName(f), File.ReadAllText(f))).ToList(), []);

        var work = cache + "-" + Guid.NewGuid().ToString("N")[..8];
        var inDir = Path.Combine(work, "proto");
        var genDir = Path.Combine(work, "out");
        Directory.CreateDirectory(inDir);
        Directory.CreateDirectory(genDir);
        foreach (var (name, text) in sources)
        {
            var path = Path.Combine(inDir, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        var (ok, output) = Protoc(inDir, sources.Select(s => s.Name), "--csharp_out=" + genDir, "--grpc_out=" + genDir,
            "--plugin=protoc-gen-grpc=" + Path.Combine(RpcToolsDir, "tools", OperatingSystem.IsWindows() ? "grpc_csharp_plugin.exe" : "grpc_csharp_plugin"));
        if (!ok)
        {
            try { Directory.Delete(work, true); } catch { }
            return ([], ProtocErrors(output.Replace(inDir.Replace('\\', '/') + "/", "").Replace(inDir + Path.DirectorySeparatorChar, "")));
        }
        File.WriteAllText(Path.Combine(work, ".ready"), "ok");
        try { Directory.Move(work, cache); }
        catch (IOException) { try { Directory.Delete(work, true); } catch { } }
        var final = File.Exists(Path.Combine(cache, ".ready")) ? outDir : genDir;
        return (Directory.GetFiles(final, "*.cs").Order(StringComparer.Ordinal).Select(f => ("gen/" + Path.GetFileName(f), File.ReadAllText(f))).ToList(), []);
    }

    public static List<(string Name, string Text)> ProtoSources(JsonNode? proto) => proto switch
    {
        null => [],
        JsonObject files => files.Select(kv => (kv.Key, Builds.Text(kv.Value) ?? "")).ToList(),
        _ => Builds.Text(proto) is { Length: > 0 } one ? [("service.proto", one)] : [],
    };

    /// <summary>Runs protoc in a folder with the well-known types and google/api on the include path.</summary>
    public static (bool Ok, string Output) Protoc(string protoDir, IEnumerable<string> files, params string[] args)
    {
        var tools = RpcToolsDir;
        var psi = new ProcessStartInfo(Path.Combine(tools, "tools", OperatingSystem.IsWindows() ? "protoc.exe" : "protoc"))
        {
            WorkingDirectory = protoDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--proto_path=" + protoDir);
        psi.ArgumentList.Add("--proto_path=" + Path.Combine(tools, "include"));
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var f in files) psi.ArgumentList.Add(f);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var outText = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(20_000)) { try { p.Kill(true); } catch { } return (false, "protoc did not finish in 20 seconds"); }
        return (p.ExitCode == 0, (outText + err.Result).Trim());
    }

    /// <summary>protoc reports "service.proto:12:3: message" lines: one compile error each, on the .proto's own line.</summary>
    static List<Diag> ProtocErrors(string output)
    {
        var list = new List<Diag>();
        foreach (var line in output.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^(?<file>.+?\.proto):(?<line>\d+):(?<col>\d+):\s*(?<msg>.*)$");
            list.Add(m.Success
                ? new Diag("error", "protoc", m.Groups["msg"].Value, int.Parse(m.Groups["line"].Value), int.Parse(m.Groups["col"].Value), m.Groups["file"].Value)
                : new Diag("error", "protoc", line.Trim(), 0, 0, ""));
        }
        if (list.Count == 0) list.Add(new Diag("error", "protoc", "protoc failed without a message", 0, 0, ""));
        return list;
    }

    /// <summary>Compiled into every gRPC/GraphQL program: loads the libraries from the cache folder named in the runtimeconfig.</summary>
    const string RpcSupportSource = """
        #nullable enable
        internal static class DojoRpcLoader
        {
            [System.Runtime.CompilerServices.ModuleInitializer]
            internal static void Init()
            {
                var dir = System.AppContext.GetData("Dojo.RpcDir") as string;
                if (string.IsNullOrEmpty(dir)) return;
                System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
                {
                    var path = System.IO.Path.Combine(dir, name.Name + ".dll");
                    return System.IO.File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
                };
            }
        }
        """;

    /// <summary>
    /// gRPC programs: the usings a grpc-dotnet project uses everywhere, HTTP/2 without TLS for web steps (set before the
    /// host reads its configuration), and DojoGrpc, the helpers the hidden tests use.
    /// </summary>
    const string GrpcSupportSource = """
        global using Grpc.Core;
        global using Grpc.Net.Client;
        global using Google.Protobuf;
        global using Google.Protobuf.WellKnownTypes;

        #nullable enable
        public static class DojoGrpc
        {
            [System.Runtime.CompilerServices.ModuleInitializer]
            internal static void Init()
            {
                // Kestrel serves gRPC over HTTP/2. Without TLS there is no ALPN to negotiate it, so the endpoint speaks HTTP/2
                // only ("prior knowledge"), as a local gRPC service behind a TLS-terminating proxy does.
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOJO_WEB_URL")))
                    Environment.SetEnvironmentVariable("Kestrel__EndpointDefaults__Protocols", "Http2");
            }

            /// <summary>A real gRPC channel to the server under test (HTTP/2 to the same address the HttpClient uses).</summary>
            public static GrpcChannel Channel(System.Net.Http.HttpClient http, GrpcChannelOptions? options = null) =>
                GrpcChannel.ForAddress(http.BaseAddress!, options ?? new GrpcChannelOptions());

            /// <summary>Runs a call that should fail and returns its RpcException (null when it did not fail).</summary>
            public static async Task<RpcException?> Fails(Func<Task> call)
            {
                try { await call(); return null; }
                catch (RpcException e) { return e; }
            }

            /// <summary>One row: the call ended with this status code.</summary>
            public static async Task Status(string name, StatusCode expected, Func<Task> call)
            {
                StatusCode actual = StatusCode.OK; string detail = "";
                try { await call(); }
                catch (RpcException e) { actual = e.StatusCode; detail = e.Status.Detail; }
                catch (Exception e) { Dojo.Check(name, false, "expected status " + expected + " but the call threw " + e.GetType().Name + ": " + e.Message); return; }
                Dojo.Check(name, actual == expected, "expected status " + expected + " but got " + actual + (detail.Length > 0 ? " (" + detail + ")" : ""));
            }

            /// <summary>An HTTP/2 request for JSON transcoding and gRPC-Web calls (HttpRequestMessage defaults to HTTP/1.1).</summary>
            public static System.Net.Http.HttpRequestMessage Request(System.Net.Http.HttpMethod method, string url, System.Net.Http.HttpContent? content = null) =>
                new(method, url) { Content = content, Version = System.Net.HttpVersion.Version20, VersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionExact };
        }
        """;

    /// <summary>GraphQL programs: Hot Chocolate's namespaces and DojoGraphQL, a plain HTTP POST client for the hidden tests.</summary>
    const string GraphQLSupportSource = """
        global using HotChocolate;
        global using HotChocolate.Types;
        global using HotChocolate.Execution;
        global using GreenDonut;

        #nullable enable
        public static class DojoGraphQL
        {
            /// <summary>POST /graphql with { query, variables } as JSON, the way every GraphQL client does. Returns the response body.</summary>
            public static async Task<System.Text.Json.JsonElement> Post(System.Net.Http.HttpClient http, string query, object? variables = null, string path = "/graphql", string? operationName = null)
            {
                var body = new Dictionary<string, object?> { ["query"] = query };
                if (variables is not null) body["variables"] = variables;
                if (operationName is not null) body["operationName"] = operationName;
                var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, path)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(body),
                    Version = http.DefaultRequestVersion, VersionPolicy = http.DefaultVersionPolicy,
                };
                req.Headers.Accept.ParseAdd("application/graphql-response+json, application/json;q=0.9");
                var r = await http.SendAsync(req);
                var text = await r.Content.ReadAsStringAsync();
                try { return System.Text.Json.JsonDocument.Parse(text).RootElement.Clone(); }
                catch (System.Text.Json.JsonException) { return default; }
            }

            /// <summary>A value by dotted path ("data.book.title", "data.books.0.title"); null when it is missing. Numbers and booleans come back as raw JSON text.</summary>
            public static string? At(System.Text.Json.JsonElement json, string path)
            {
                var cur = json;
                foreach (var part in path.Split('.'))
                {
                    if (cur.ValueKind == System.Text.Json.JsonValueKind.Object && cur.TryGetProperty(part, out var next)) cur = next;
                    else if (cur.ValueKind == System.Text.Json.JsonValueKind.Array && int.TryParse(part, out var i) && i < cur.GetArrayLength()) cur = cur[i];
                    else return null;
                }
                return cur.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.String => cur.GetString(),
                    System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => null,
                    _ => cur.GetRawText(),
                };
            }

            /// <summary>The number of items in an array by dotted path (-1 when it is not an array).</summary>
            public static int Count(System.Text.Json.JsonElement json, string path)
            {
                var raw = At(json, path);
                if (raw is null) return -1;
                try { var e = System.Text.Json.JsonDocument.Parse(raw).RootElement; return e.ValueKind == System.Text.Json.JsonValueKind.Array ? e.GetArrayLength() : -1; }
                catch { return -1; }
            }

            /// <summary>The messages of the "errors" array (empty when there are none).</summary>
            public static List<string> Errors(System.Text.Json.JsonElement json)
            {
                var list = new List<string>();
                if (json.ValueKind == System.Text.Json.JsonValueKind.Object && json.TryGetProperty("errors", out var errs) && errs.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var e in errs.EnumerateArray())
                        list.Add(e.TryGetProperty("message", out var m) ? m.GetString() ?? "" : e.GetRawText());
                return list;
            }

            /// <summary>An error's extensions.code by index ("" when missing).</summary>
            public static string Code(System.Text.Json.JsonElement json, int index = 0) =>
                At(json, "errors." + index + ".extensions.code") ?? "";
        }
        """;
}
