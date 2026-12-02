using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeDojo;

/// <summary>
/// The dependency graph behind the architecture topic's <c>"archgraph"</c> cards (drawn by ui/archviz.js).
/// It compiles C# files with Roslyn (no emit, nothing runs), finds every top-level type, puts it in a layer by its
/// namespace, and records each type it really depends on: base types and interfaces, attributes, field, property and
/// parameter types, objects it creates, members and extension methods it calls. Dependencies on well-known frameworks
/// (EF Core, ASP.NET Core, DataAnnotations, ...) become edges to framework boxes. Each edge is then judged by the
/// card's rules (by default the Clean Architecture dependency rule): an edge from a layer to one it may not use is a
/// violation, with the file, line and source text that caused it. Layer pairs that depend on each other are reported
/// as cycles, which is what would stop the layers being separate projects.
/// </summary>
public static class ArchGraph
{
    public record FileIn(string? Path, JsonNode? Code);
    public record Request(List<FileIn>? Files, JsonNode? Code, List<string>? Layers, Dictionary<string, List<string>>? Rules,
        Dictionary<string, string>? Map);
    public record Node(string Id, string Name, string Kind, string Layer, string Namespace, string File, int Line);
    public record Edge(string From, string To, string Kind, int Count, string File, int Line, string Text, bool Violation, string? Why);
    public record LayerLink(string From, string To, int Count, bool Violation);
    public record SourceFile(string Path, string Code);
    public record Response(List<string> Layers, List<Node> Nodes, List<Edge> Edges, List<string> Frameworks, List<LayerLink> Links,
        List<string> Cycles, List<SourceFile> Files, List<Diag> Diagnostics, string? Error)
    {
        public int Violations => Edges.Count(e => e.Violation);
    }

    public static readonly string[] DefaultLayers = ["Web", "Infrastructure", "Application", "Domain"];

    /// <summary>The Clean Architecture dependency rule. "frameworks" allows every framework; "*" allows anything.</summary>
    public static readonly Dictionary<string, List<string>> DefaultRules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Domain"] = [],
        ["Application"] = ["Domain", "Microsoft.Extensions"],
        ["Infrastructure"] = ["Application", "Domain", "frameworks"],
        ["Web"] = ["Application", "Infrastructure", "Domain", "frameworks"],
        ["Tests"] = ["*"],
    };

    /// <summary>Namespaces shown as framework boxes. Everything else outside the learner's code is the base library, ignored.</summary>
    static readonly (string Prefix, string Name)[] Frameworks =
    [
        ("Microsoft.EntityFrameworkCore", "EF Core"),
        ("Microsoft.AspNetCore", "ASP.NET Core"),
        ("Microsoft.Data.Sqlite", "SQLite"),
        ("System.ComponentModel.DataAnnotations", "DataAnnotations"),
        ("Microsoft.Extensions", "Microsoft.Extensions"),
        ("System.Net.Http", "HttpClient"),
        ("System.Text.Json", "System.Text.Json"),
        ("System.Data", "ADO.NET"),
        ("Xunit", "xUnit"),
    ];

    const string Implicit = "global using System;\nglobal using System.Collections.Generic;\nglobal using System.IO;\nglobal using System.Linq;\n" +
                            "global using System.Text;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\n";

    static readonly Regex FileMarker = new(@"^\s*//\s*=*\s*[Ff]ile:\s*(?<path>\S+?)\s*=*\s*$", RegexOptions.Compiled);

    public static void Map(WebApplication app, CSharpRunner runner, JsonSerializerOptions json) =>
        app.MapPost("/api/archgraph", (Request req) => Results.Json(Analyze(runner.IntelReferences, req), json));

    /// <summary>Lines (a string or an array of strings) as one string.</summary>
    static string Text(JsonNode? n) => n switch
    {
        null => "",
        JsonArray a => string.Join("\n", a.Select(x => (string?)x ?? "")),
        _ => n.GetValueKind() == JsonValueKind.String ? (string?)n ?? "" : n.ToJsonString(),
    };

    /// <summary>The files to analyse: the given ones, or one code text split at "// File: path.cs" marker lines.</summary>
    public static List<SourceFile> Files(Request req)
    {
        var files = new List<SourceFile>();
        foreach (var f in req.Files ?? []) files.Add(new(f.Path is { Length: > 0 } p ? p : $"File{files.Count + 1}.cs", Text(f.Code)));
        var code = Text(req.Code);
        if (code.Length == 0) return files;
        string? path = null;
        var buf = new List<string>();
        void Flush() { if (buf.Count > 0 && (path is not null || buf.Any(l => l.Trim().Length > 0))) files.Add(new(path ?? "Program.cs", string.Join("\n", buf))); buf.Clear(); }
        foreach (var line in code.Replace("\r\n", "\n").Split('\n'))
        {
            var m = FileMarker.Match(line);
            if (m.Success) { Flush(); path = m.Groups["path"].Value; continue; }
            buf.Add(line);
        }
        Flush();
        return files;
    }

    public static Response Analyze(IReadOnlyList<MetadataReference> refs, Request req)
    {
        var files = Files(req);
        var layers = req.Layers is { Count: > 0 } ls ? ls : [.. DefaultLayers];
        if (files.Count == 0) return new(layers, [], [], [], [], [], files, [], "Give some C# code to draw.");
        if (files.Sum(f => f.Code.Length) > 200_000) return new(layers, [], [], [], [], [], files, [], "That is too much code to draw at once.");
        var usesDefaults = req.Rules is null && req.Map is null && layers.All(l => DefaultRules.ContainsKey(l));
        var rules = req.Rules is not null ? new Dictionary<string, List<string>>(req.Rules, StringComparer.OrdinalIgnoreCase)
                  : usesDefaults ? DefaultRules : new(StringComparer.OrdinalIgnoreCase);

        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = files.Select(f => CSharpSyntaxTree.ParseText(f.Code, parse, path: f.Path)).ToList();
        var compilation = CSharpCompilation.Create("ArchGraph",
            [.. trees, CSharpSyntaxTree.ParseText(Implicit, parse, path: "Usings.cs")], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var diags = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.IsInSource && d.Location.SourceTree?.FilePath != "Usings.cs")
            .Take(12)
            .Select(d => { var span = d.Location.GetLineSpan(); return new Diag("error", d.Id, d.GetMessage(), span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, span.Path); })
            .ToList();

        // Layer of a namespace: the longest "map" prefix, else the first namespace segment named like a layer.
        string LayerOf(string ns)
        {
            if (req.Map is { Count: > 0 } map)
            {
                var best = map.Where(kv => ns == kv.Key || ns.StartsWith(kv.Key + ".", StringComparison.Ordinal)).OrderByDescending(kv => kv.Key.Length).FirstOrDefault();
                return best.Value ?? "Other";
            }
            foreach (var seg in ns.Split('.'))
                if (layers.FirstOrDefault(l => string.Equals(l, seg, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
            return "Other";
        }

        var nodes = new List<Node>();
        var byId = new Dictionary<string, Node>();
        var decls = new List<(BaseTypeDeclarationSyntax? Type, DelegateDeclarationSyntax? Del, SemanticModel Model, Node Node)>();
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot();
            foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
            {
                if (member is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)) continue;
                if (member.Ancestors().Any(a => a is BaseTypeDeclarationSyntax)) continue;   // nested types belong to their outer type
                if (model.GetDeclaredSymbol(member) is not INamedTypeSymbol sym) continue;
                var id = Id(sym);
                if (byId.ContainsKey(id)) continue;     // a partial type declared twice: one node
                var ns = sym.ContainingNamespace?.IsGlobalNamespace == false ? sym.ContainingNamespace.ToDisplayString() : "";
                var kind = member switch
                {
                    RecordDeclarationSyntax r => r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record struct" : "record",
                    InterfaceDeclarationSyntax => "interface",
                    StructDeclarationSyntax => "struct",
                    EnumDeclarationSyntax => "enum",
                    DelegateDeclarationSyntax => "delegate",
                    _ => sym.IsStatic ? "static class" : sym.IsAbstract ? "abstract class" : "class",
                };
                var line = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var node = new Node(id, sym.Name + (sym.TypeParameters.Length > 0 ? $"<{string.Join(",", sym.TypeParameters.Select(t => t.Name))}>" : ""),
                    kind, LayerOf(ns), ns, tree.FilePath, line);
                nodes.Add(node);
                byId[id] = node;
                decls.Add((member as BaseTypeDeclarationSyntax, member as DelegateDeclarationSyntax, model, node));
            }
        }
        // Partial declarations elsewhere also feed the same node.
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var member in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (member.Ancestors().Any(a => a is BaseTypeDeclarationSyntax)) continue;
                if (model.GetDeclaredSymbol(member) is not INamedTypeSymbol sym || !byId.TryGetValue(Id(sym), out var node)) continue;
                if (decls.Any(d => d.Type == member)) continue;
                decls.Add((member, null, model, node));
            }
        }

        var lines = files.ToDictionary(f => f.Path, f => f.Code.Replace("\r\n", "\n").Split('\n'));
        var found = new Dictionary<(string From, string To), (string Kind, int Count, string File, int Line, string Text)>();
        var frameworksUsed = new List<string>();
        foreach (var (type, del, model, node) in decls)
        {
            SyntaxNode decl = (SyntaxNode?)type ?? del!;
            foreach (var n in decl.DescendantNodes())
            {
                if (n is not (SimpleNameSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or PredefinedTypeSyntax)) continue;
                if (n is PredefinedTypeSyntax) continue;
                // The right-hand name of A.B is bound on its own; skip the qualified wrapper, keep both parts.
                var info = model.GetSymbolInfo(n);
                var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                var target = TargetType(symbol);
                if (target is null) continue;
                string to;
                if (target.Locations.Any(l => l.IsInSource))
                {
                    var outer = target;
                    while (outer.ContainingType is not null) outer = outer.ContainingType;
                    to = Id(outer.OriginalDefinition);
                    if (!byId.ContainsKey(to) || to == node.Id) continue;
                }
                else
                {
                    var ns = target.ContainingNamespace?.ToDisplayString() ?? "";
                    var fw = Frameworks.FirstOrDefault(f => ns == f.Prefix || ns.StartsWith(f.Prefix + ".", StringComparison.Ordinal)).Name;
                    if (fw is null) continue;
                    to = "fw:" + fw;
                    if (!frameworksUsed.Contains(fw)) frameworksUsed.Add(fw);
                }
                var kind = KindOf(n, decl);
                var span = n.GetLocation().GetLineSpan();
                var lineNo = span.StartLinePosition.Line + 1;
                var text = lines.TryGetValue(span.Path, out var ls2) && lineNo - 1 < ls2.Length ? ls2[lineNo - 1].Trim() : "";
                var key = (node.Id, to);
                if (found.TryGetValue(key, out var seen))
                    found[key] = Rank(kind) < Rank(seen.Kind) ? (kind, seen.Count + 1, span.Path, lineNo, text) : seen with { Count = seen.Count + 1 };
                else found[key] = (kind, 1, span.Path, lineNo, text);
            }
        }

        bool Allowed(string fromLayer, string to)
        {
            if (!rules.TryGetValue(fromLayer, out var allowed)) return true;            // no rule for this layer: anything goes
            if (allowed.Contains("*")) return true;
            if (to.StartsWith("fw:"))
            {
                var fw = to[3..];
                return allowed.Contains("frameworks", StringComparer.OrdinalIgnoreCase) || allowed.Contains(fw, StringComparer.OrdinalIgnoreCase);
            }
            var toLayer = byId[to].Layer;
            return toLayer == fromLayer || toLayer == "Other" || allowed.Contains(toLayer, StringComparer.OrdinalIgnoreCase);
        }

        string Why(Node from, string to)
        {
            if (to.StartsWith("fw:"))
                return $"{from.Layer} must not depend on {to[3..]}: frameworks belong at the edge, so the {from.Layer.ToLowerInvariant()} code can be tested and changed without them.";
            var target = byId[to];
            var allowed = rules.TryGetValue(from.Layer, out var a) ? a.Where(x => x is not ("frameworks" or "*")).ToList() : [];
            return $"{from.Layer} must not depend on {target.Layer}" +
                   (allowed.Count == 0 ? $": {from.Layer} depends on nothing else in the solution." : $" ({from.Layer} may only use {string.Join(", ", allowed)}).");
        }

        var edges = found.Select(kv =>
        {
            var from = byId[kv.Key.From];
            var ok = Allowed(from.Layer, kv.Key.To);
            return new Edge(kv.Key.From, kv.Key.To, kv.Value.Kind, kv.Value.Count, kv.Value.File, kv.Value.Line, kv.Value.Text, !ok, ok ? null : Why(from, kv.Key.To));
        }).OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ToList();

        // Layer to layer: what each project would have to reference.
        var links = edges.Select(e => (From: byId[e.From].Layer, To: e.To.StartsWith("fw:") ? e.To[3..] : byId[e.To].Layer, e.Violation))
            .Where(x => x.From != x.To)
            .GroupBy(x => (x.From, x.To))
            .Select(g => new LayerLink(g.Key.From, g.Key.To, g.Count(), g.Any(x => x.Violation)))
            .ToList();
        var cycles = links.Where(l => string.CompareOrdinal(l.From, l.To) < 0 && links.Any(o => o.From == l.To && o.To == l.From))
            .Select(l => $"{l.From} ⇄ {l.To}").ToList();

        // Layers that have types but were not listed (Other, a mapped name) are drawn after the listed ones.
        var shownLayers = layers.Concat(nodes.Select(n => n.Layer).Where(l => !layers.Contains(l)).Distinct()).ToList();
        return new(shownLayers, nodes, edges, frameworksUsed, links, cycles, files, diags, null);
    }

    static string Id(INamedTypeSymbol t) => t.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");

    static INamedTypeSymbol? TargetType(ISymbol? symbol) => symbol switch
    {
        null => null,
        INamedTypeSymbol t when t.TypeKind != TypeKind.Error => t.OriginalDefinition,
        IMethodSymbol { MethodKind: MethodKind.Constructor } m => m.ContainingType?.OriginalDefinition,
        IMethodSymbol m => (m.ReducedFrom ?? m).ContainingType?.OriginalDefinition,
        IPropertySymbol or IFieldSymbol or IEventSymbol => symbol.ContainingType?.OriginalDefinition,
        IAliasSymbol a => TargetType(a.Target),
        _ => null,
    };

    /// <summary>How a reference is used, from the syntax around it.</summary>
    static string KindOf(SyntaxNode n, SyntaxNode decl)
    {
        if (n is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax) return "creates";
        for (var a = n.Parent; a is not null && a != decl; a = a.Parent)
        {
            switch (a)
            {
                case AttributeSyntax: return "attribute";
                case BaseListSyntax: return "inherits";
                case ObjectCreationExpressionSyntax: return "creates";
                case InvocationExpressionSyntax inv when inv.Expression.Span.Contains(n.Span): return "calls";
                case ParameterSyntax: return "parameter";
                case FieldDeclarationSyntax or PropertyDeclarationSyntax: return "field";
                case MethodDeclarationSyntax m when m.ReturnType.Span.Contains(n.Span): return "returns";
                case BlockSyntax or ArrowExpressionClauseSyntax: return "uses";
            }
        }
        return "uses";
    }

    static int Rank(string kind) => kind switch
    {
        "inherits" => 0, "attribute" => 1, "field" => 2, "parameter" => 3, "returns" => 4, "creates" => 5, "calls" => 6, _ => 7,
    };

    /// <summary>`dojo validate`: the card's code compiles, its layers and rules make sense, and "expect" counts the violations.</summary>
    public static IEnumerable<string> Check(CSharpRunner runner, JsonObject step)
    {
        if (step["archgraph"] is not { } node) yield break;
        if ((string?)step["type"] != "learn") yield return "\"archgraph\" only works on learn cards";
        if (node is not JsonObject card) { yield return "\"archgraph\" must be an object"; yield break; }
        Request req;
        string? parseError = null;
        try { req = card.Deserialize<Request>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!; }
        catch (JsonException e) { req = new(null, null, null, null, null); parseError = e.Message; }
        if (parseError is not null) { yield return "archgraph: " + parseError; yield break; }
        if (req.Files is null && req.Code is null) { yield return "archgraph needs \"files\" ([{ path, code }]) or \"code\""; yield break; }
        var r = Analyze(runner.IntelReferences, req);
        if (r.Error is not null) { yield return "archgraph: " + r.Error; yield break; }
        if ((bool?)card["allowErrors"] != true)
            foreach (var d in r.Diagnostics) yield return $"archgraph: {d.File} line {d.Line}: {d.Id} {d.Message}";
        if (r.Nodes.Count == 0) yield return "archgraph: no types found";
        var known = r.Layers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (layer, allowed) in req.Rules ?? [])
        {
            if (!known.Contains(layer)) yield return $"archgraph rules: layer \"{layer}\" is not in \"layers\"";
            foreach (var a in allowed)
                if (a is not ("*" or "frameworks") && !known.Contains(a) && !Frameworks.Any(f => f.Name.Equals(a, StringComparison.OrdinalIgnoreCase)))
                    yield return $"archgraph rules: {layer} allows \"{a}\", which is neither a layer nor a framework ({string.Join(", ", Frameworks.Select(f => f.Name))})";
        }
        if (req.Layers is { Count: > 0 } && r.Nodes.Any(n => n.Layer == "Other") && (bool?)card["allowOther"] != true)
            yield return $"archgraph: some types are in no layer ({string.Join(", ", r.Nodes.Where(n => n.Layer == "Other").Select(n => n.Name).Take(5))}); fix their namespaces, add a \"map\", or set \"allowOther\": true";
        if (card["expect"] is JsonValue ev && ev.TryGetValue<int>(out var expect) && expect != r.Violations)
            yield return $"archgraph: \"expect\" says {expect} violations but the code has {r.Violations}" +
                         (r.Violations > 0 ? ": " + string.Join("; ", r.Edges.Where(e => e.Violation).Select(e => $"{e.From} -> {e.To} (line {e.Line})")) : "");
        if ((string?)card["focus"] is { } focus && !r.Nodes.Any(n => n.Name == focus || n.Id == focus)) yield return $"archgraph \"focus\": no type named {focus}";
    }
}

/// <summary>
/// `dojo validate` for the DDD visuals (<c>"dddviz"</c>, drawn by ui/dddviz.js): a context map, an event-storming board,
/// an aggregate diagram and the architecture-styles comparison. Catches what would draw a wrong picture: relations to
/// contexts that do not exist, unknown DDD patterns, sticky kinds the board does not know, invariants that touch fields
/// the aggregate does not have.
/// </summary>
public static class DddViz
{
    static readonly string[] Kinds = ["contextmap", "eventstorm", "aggregate", "styles"];
    static readonly string[] Subdomains = ["core", "supporting", "generic", "legacy", "external"];
    static readonly string[] EndPatterns = ["OHS", "PL", "ACL", "CF", "U", "D"];
    static readonly string[] Relations = ["customer-supplier", "partnership", "shared-kernel", "separate-ways", "conformist", "big-ball-of-mud", ""];
    static readonly string[] Stickies = ["actor", "readmodel", "command", "aggregate", "system", "event", "policy", "hotspot"];
    static readonly string[] Styles = ["layered", "hexagonal", "onion", "clean", "slices"];

    public static IEnumerable<string> Check(JsonObject step)
    {
        if (step["dddviz"] is not { } node) yield break;
        if ((string?)step["type"] != "learn") yield return "\"dddviz\" only works on learn cards";
        if (node is not JsonObject viz) { yield return "\"dddviz\" must be an object"; yield break; }
        var kind = (string?)viz["kind"] ?? "";
        if (!Kinds.Contains(kind)) { yield return $"dddviz kind \"{kind}\" is unknown (use {string.Join(", ", Kinds)})"; yield break; }
        var issues = kind switch
        {
            "contextmap" => ContextMap(viz),
            "eventstorm" => EventStorm(viz),
            "aggregate" => Aggregate(viz),
            _ => StylesCard(viz),
        };
        foreach (var i in issues) yield return "dddviz " + kind + ": " + i;
    }

    static IEnumerable<string> ContextMap(JsonObject viz)
    {
        var contexts = (viz["contexts"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (contexts.Count < 2) { yield return "needs at least 2 \"contexts\""; yield break; }
        var ids = new HashSet<string>();
        foreach (var c in contexts)
        {
            var id = (string?)c["id"];
            if (id is not { Length: > 0 }) { yield return "every context needs an \"id\""; continue; }
            if (!ids.Add(id)) yield return $"context id {id} is used twice";
            if ((string?)c["name"] is not { Length: > 0 }) yield return $"context {id} needs a \"name\"";
            if ((string?)c["type"] is { } t && !Subdomains.Contains(t)) yield return $"context {id}: type must be one of {string.Join(", ", Subdomains)}";
        }
        foreach (var r in (viz["relations"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var up = (string?)r["up"]; var down = (string?)r["down"];
            if (up is null || down is null || !ids.Contains(up) || !ids.Contains(down)) { yield return $"relation {up} -> {down}: \"up\" and \"down\" must be context ids"; continue; }
            if (up == down) yield return $"relation {up} -> {down} points at itself";
            foreach (var end in new[] { "upstream", "downstream" })
                foreach (var p in (r[end] as JsonArray ?? []).Select(x => (string?)x))
                    if (!EndPatterns.Contains(p ?? "")) yield return $"relation {up} -> {down}: {end} pattern \"{p}\" is unknown (use {string.Join(", ", EndPatterns)})";
            if ((string?)r["kind"] is { } k && !Relations.Contains(k)) yield return $"relation {up} -> {down}: kind must be one of {string.Join(", ", Relations.Where(x => x.Length > 0))}";
        }
    }

    static IEnumerable<string> EventStorm(JsonObject viz)
    {
        var cols = (viz["columns"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (cols.Count < 2) { yield return "needs at least 2 \"columns\" (one per step of the flow)"; yield break; }
        var events = new HashSet<string>();
        for (var i = 0; i < cols.Count; i++)
        {
            foreach (var (k, v) in cols[i])
            {
                if (!Stickies.Contains(k)) { yield return $"column {i + 1}: \"{k}\" is not a sticky kind (use {string.Join(", ", Stickies)})"; continue; }
                if (v is JsonArray arr ? arr.Any(x => (string?)x is not { Length: > 0 }) : (string?)v is not { Length: > 0 }) yield return $"column {i + 1}: {k} must be text (or a list of texts)";
            }
            if (cols[i]["event"] is null) yield return $"column {i + 1} needs an \"event\": every step of the flow ends in something that happened";
            else if ((string?)cols[i]["event"] is { } ev && !events.Add(ev)) yield return $"event \"{ev}\" appears twice; arranging the board needs unique events";
        }
        if ((string?)viz["arrange"] is { } a && a != "events") yield return "\"arrange\" can only be \"events\"";
    }

    static IEnumerable<string> Aggregate(JsonObject viz)
    {
        if (viz["root"] is not JsonObject root || (string?)root["name"] is not { Length: > 0 }) { yield return "needs \"root\": { name, fields }"; yield break; }
        var fields = new HashSet<string>(StringComparer.Ordinal);
        void Add(JsonObject? o) { foreach (var f in (o?["fields"] as JsonArray ?? []).Select(x => (string?)x)) if (f is { Length: > 0 }) fields.Add(f.Split(':')[0].Trim()); }
        Add(root);
        foreach (var part in new[] { "entities", "values" })
            foreach (var e in (viz[part] as JsonArray ?? []).OfType<JsonObject>())
            {
                if ((string?)e["name"] is not { Length: > 0 }) yield return $"every one of \"{part}\" needs a \"name\"";
                Add(e);
                fields.Add((string?)e["name"] ?? "");
            }
        foreach (var r in (viz["refs"] as JsonArray ?? []).OfType<JsonObject>())
            if ((string?)r["field"] is not { Length: > 0 } || (string?)r["to"] is not { Length: > 0 }) yield return "every ref needs \"field\" (the id it holds) and \"to\" (the other aggregate)";
            else fields.Add((string)r["field"]!);
        var invariants = (viz["invariants"] as JsonArray ?? []).ToList();
        if (invariants.Count == 0) yield return "needs at least one invariant: an aggregate exists to protect them";
        foreach (var inv in invariants.OfType<JsonObject>())
            foreach (var t in (inv["touches"] as JsonArray ?? []).Select(x => (string?)x))
                if (!fields.Contains(t ?? "")) yield return $"invariant \"{(string?)inv["text"]}\" touches \"{t}\", which is not a field, part or ref of the aggregate";
    }

    static IEnumerable<string> StylesCard(JsonObject viz)
    {
        foreach (var s in (viz["show"] as JsonArray ?? []).Select(x => (string?)x))
            if (!Styles.Contains(s ?? "")) yield return $"style \"{s}\" is unknown (use {string.Join(", ", Styles)})";
        if ((string?)viz["focus"] is { } f && !Styles.Contains(f)) yield return $"focus \"{f}\" is unknown";
    }
}
