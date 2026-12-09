using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace CodeDojo;

/// <summary>
/// The C# reviewer: Roslyn's syntax tree and semantic model over the learner's code (inside the step's template, so
/// the types the harness declares resolve), plus the compiler's own warnings. Every rule here is written to stay
/// quiet when it is not sure: a rule that needs a type and cannot get one says nothing.
/// </summary>
public static partial class CodeReview
{
    /// <summary>Every rule the offline reviewer has, by language.</summary>
    public static IReadOnlyList<Rule> Rules => AllRules.Value;
    static readonly Lazy<IReadOnlyList<Rule>> AllRules = new(() => [.. CSharpRules!, .. PolyRules!]);

    static readonly Rule[] CSharpRules =
    [
        // ---- C#: correctness
        new("async-void", "csharp", MustFix, "async void method"),
        new("blocking-async", "csharp", MustFix, "Blocking on a Task with .Result / .Wait()"),
        new("unawaited-call", "csharp", MustFix, "Async call that is not awaited"),
        new("empty-catch", "csharp", MustFix, "Empty catch block"),
        new("throw-ex", "csharp", MustFix, "throw ex; resets the stack trace"),
        new("nan-compare", "csharp", MustFix, "Comparing with NaN using =="),
        new("likely-bug", "csharp", MustFix, "A construct the compiler flags as a likely mistake"),
        new("swallowed-exception", "csharp", ShouldFix, "Catches every exception and hides it"),
        new("lost-inner-exception", "csharp", ShouldFix, "New exception thrown without the original as its inner exception"),
        new("throw-base-exception", "csharp", ShouldFix, "throw new Exception(...) instead of a specific type"),
        new("float-equality", "csharp", ShouldFix, "== on floating-point values"),
        new("missing-dispose", "csharp", ShouldFix, "IDisposable created without using"),
        new("empty-input", "csharp", ShouldFix, "No handling for an empty collection or string"),
        new("possible-null", "csharp", ShouldFix, "Possible null reference the compiler warns about"),
        new("async-without-await", "csharp", ShouldFix, "async method with no await"),
        new("thread-sleep-async", "csharp", ShouldFix, "Thread.Sleep inside async code"),
        new("lock-target", "csharp", ShouldFix, "lock on this, a Type or a string"),
        new("unreachable-code", "csharp", ShouldFix, "Unreachable code"),
        // ---- C#: performance
        new("string-concat-loop", "csharp", ShouldFix, "String built with += inside a loop"),
        new("count-any", "csharp", ShouldFix, "Count() compared with zero instead of Any()"),
        new("multiple-enumeration", "csharp", ShouldFix, "IEnumerable enumerated more than once"),
        new("httpclient-in-loop", "csharp", ShouldFix, "new HttpClient() inside a loop"),
        new("random-in-loop", "csharp", Nit, "new Random() inside a loop"),
        new("count-property", "csharp", Nit, "Count() where the Count / Length property exists"),
        new("where-terminal", "csharp", Nit, "Where(p).First() instead of First(p)"),
        new("containskey-indexer", "csharp", Nit, "ContainsKey followed by the indexer: two lookups"),
        new("redundant-tolist", "csharp", Nit, "ToList() only to loop once"),
        // ---- C#: design and readability
        new("public-field", "csharp", ShouldFix, "Public mutable field"),
        new("deep-nesting", "csharp", ShouldFix, "Deeply nested control flow"),
        new("long-method", "csharp", ShouldFix, "Long method"),
        new("duplicate-code", "csharp", ShouldFix, "Duplicated block of statements"),
        new("identical-branches", "csharp", ShouldFix, "if and else do the same thing"),
        new("unused-variable", "csharp", ShouldFix, "Unused variable, field or local function"),
        new("tolower-compare", "csharp", ShouldFix, "Case-insensitive compare through ToLower() / ToUpper()"),
        new("goto", "csharp", ShouldFix, "goto"),
        new("unused-parameter", "csharp", Nit, "Unused parameter"),
        new("unused-using", "csharp", Nit, "Unused using directive"),
        new("too-many-parameters", "csharp", Nit, "Method with more than five parameters"),
        new("magic-number", "csharp", Nit, "Magic number"),
        new("unclear-name", "csharp", Nit, "Single-letter or placeholder name"),
        new("naming-convention", "csharp", Nit, "Name does not follow .NET casing conventions"),
        new("commented-out-code", "csharp", Nit, "Commented-out code"),
        new("todo-comment", "csharp", Nit, "TODO left in finished code"),
        new("bool-compare", "csharp", Nit, "Comparing a bool with true / false"),
        new("bool-return", "csharp", Nit, "if (x) return true; else return false;"),
        new("nested-ternary", "csharp", Nit, "Nested conditional operator"),
        new("for-foreach", "csharp", Nit, "Index loop that only reads each element"),
        new("rethrow-only", "csharp", Nit, "catch that only rethrows"),
        new("pointless-interpolation", "csharp", Nit, "$\"...\" with nothing interpolated"),
    ];

    sealed class Cs(SyntaxTree tree, SemanticModel model, TextSpan user, int lineOffset, List<Finding> findings)
    {
        public SyntaxTree Tree => tree;
        public SemanticModel Model => model;
        public TextSpan User => user;
        public List<Finding> Findings => findings;
        /// <summary>No compile errors in the learner's code: semantic answers can be trusted fully.</summary>
        public bool Clean;
        /// <summary>Namespaces the dojo imports for every program (its implicit usings).</summary>
        public HashSet<string> GlobalUsings = [];

        public bool In(SyntaxNode n) => user.Contains(n.SpanStart) && n.Span.End <= user.End;
        public bool In(TextSpan s) => user.Contains(s.Start) && s.End <= user.End;
        public int Line(int position) => tree.GetLineSpan(new TextSpan(position, 0)).StartLinePosition.Line + 1 - lineOffset;

        public void Add(string rule, string severity, SyntaxNode node, string title, string why, string? suggestion = null, string? kind = null) =>
            Add(rule, severity, node.Span, title, why, suggestion, kind);

        public void Add(string rule, string severity, TextSpan span, string title, string why, string? suggestion = null, string? kind = null)
        {
            var text = tree.GetText().ToString(span);
            findings.Add(new Finding(rule, severity, Line(span.Start), Line(Math.Max(span.Start, span.End - 1)), Quote(text), title, why,
                suggestion, suggestion is null ? null : kind ?? "example"));
        }

        public ITypeSymbol? TypeOf(ExpressionSyntax e)
        {
            var t = model.GetTypeInfo(e).Type;
            return t is null or IErrorTypeSymbol ? null : t;
        }

        public ISymbol? SymbolOf(SyntaxNode n) => model.GetSymbolInfo(n).Symbol;
    }

    static readonly SyntaxTree ImplicitUsings = CSharpSyntaxTree.ParseText(
        "global using System;\nglobal using System.Collections.Generic;\nglobal using System.IO;\nglobal using System.Linq;\nglobal using System.Text;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\n",
        CSharpRunner.ParseOptions, path: "ReviewUsings.cs");
    static readonly Lazy<List<MetadataReference>> BaseRefs = new(() => FrameworkRefs.In(Path.GetDirectoryName(typeof(object).Assembly.Location)!));

    static void CSharp(CSharpRunner? runner, Input input, List<Finding> findings, List<string> good)
    {
        var code = input.Code;
        string prefix = "", suffix = "";
        if (input.Template is { Length: > 0 } template && template.IndexOf("{{CODE}}", StringComparison.Ordinal) is var at and >= 0)
        {
            var before = template[..at].Replace("\r\n", "\n").TrimEnd('\n');
            prefix = before.Length > 0 ? before + "\n" : "";
            suffix = "\n" + template[(at + 8)..].Replace("\r\n", "\n").TrimStart('\n');
        }
        var full = prefix + code + "\n" + suffix;
        var tree = CSharpSyntaxTree.ParseText(full, CSharpRunner.ParseOptions, path: "Review.cs", encoding: Encoding.UTF8);
        var user = new TextSpan(prefix.Length, code.Length);
        if (tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error && user.IntersectsWith(d.Location.SourceSpan)))
        {
            findings.Add(new Finding(NotReviewed, Nit, 0, 0, "", "", ""));
            return;
        }

        List<SyntaxTree> trees = [tree];
        // The web helpers bring ASP.NET Core's implicit usings: only for steps that compile with them, or a learner's
        // own `using System.Text.Json;` would look redundant.
        var web = (input.Framework ?? "").Split('+').Contains("web");
        if (runner is not null) trees.AddRange(web ? runner.SupportTrees : runner.SupportTrees.Take(1)); else trees.Add(ImplicitUsings);
        if (input.FreeRun)
            trees.AddRange(CSharpRunner.PlaygroundUsings.Select(p => CSharpSyntaxTree.ParseText(p.Text, CSharpRunner.ParseOptions, path: p.Path)));
        if (runner is not null && (full.Contains("DbContext") || full.Contains("EntityFrameworkCore")) && runner.EfSupportTree is { } ef) trees.Add(ef);
        if (full.Contains("[Fact") || full.Contains("[Theory") || full.Contains("Assert.")) trees.Add(CSharpRunner.XunitUsingTree);
        var comp = CSharpCompilation.Create("Review", trees, runner?.IntelReferences ?? BaseRefs.Value,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable, concurrentBuild: false));
        var model = comp.GetSemanticModel(tree);
        var c = new Cs(tree, model, user, prefix.Count(ch => ch == '\n'), findings);
        var root = tree.GetCompilationUnitRoot();

        var diagnostics = model.GetDiagnostics().Where(d => c.In(d.Location.SourceSpan) || user.Contains(d.Location.SourceSpan.Start)).ToList();
        c.Clean = !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        c.GlobalUsings = trees.Skip(1).SelectMany(t => t.GetCompilationUnitRoot().Usings).Where(u => u.GlobalKeyword.RawKind != 0).Select(u => u.Name?.ToString() ?? "").ToHashSet();

        CompilerFindings(c, root, diagnostics);
        var nodes = root.DescendantNodes().Where(c.In).ToList();
        foreach (var node in nodes)
        {
            switch (node)
            {
                case MethodDeclarationSyntax m: Method(c, m, m.Identifier, m.Modifiers, m.ReturnType, m.ParameterList, (SyntaxNode?)m.Body ?? m.ExpressionBody, m.AttributeLists.Count > 0, local: false); break;
                case LocalFunctionStatementSyntax f: Method(c, f, f.Identifier, f.Modifiers, f.ReturnType, f.ParameterList, (SyntaxNode?)f.Body ?? f.ExpressionBody, f.AttributeLists.Count > 0, local: f.Parent is not GlobalStatementSyntax); break;   // a function among top-level statements is that program's method
                case CatchClauseSyntax k: Catch(c, k); break;
                case ObjectCreationExpressionSyntax o: Creation(c, o); break;
                case MemberAccessExpressionSyntax ma: MemberAccess(c, ma); break;
                case InvocationExpressionSyntax inv: Invocation(c, inv); break;
                case BinaryExpressionSyntax b: Binary(c, b); break;
                case AssignmentExpressionSyntax a: Assignment(c, a); break;
                case FieldDeclarationSyntax fd: Field(c, fd); break;
                case LocalDeclarationStatementSyntax ld: Local(c, ld); break;
                case ParameterSyntax p: ParameterName(c, p); break;
                case BaseTypeDeclarationSyntax t: TypeName(c, t); break;
                case PropertyDeclarationSyntax pr when char.IsLower(pr.Identifier.ValueText.FirstOrDefault('A')):
                    c.Add("naming-convention", Nit, pr.Identifier.Span, $"Property `{pr.Identifier.ValueText}` should be PascalCase",
                        "Every .NET library names properties in PascalCase. Code that follows the convention reads as part of the platform; code that does not makes each reader stop and check whether it is a field or a local.",
                        Pascal(pr.Identifier.ValueText), "replace");
                    break;
                case IfStatementSyntax i: If(c, i); break;
                case ConditionalExpressionSyntax q: Conditional(c, q); break;
                case ForStatementSyntax fs: ForLoop(c, fs); break;
                case ForEachStatementSyntax fe: ForEach(c, fe); break;
                case LockStatementSyntax l: Lock(c, l); break;
                case GotoStatementSyntax g when g.IsKind(SyntaxKind.GotoStatement):
                    c.Add("goto", ShouldFix, g, "`goto` jumps make the flow hard to follow",
                        "A reader has to hunt for the label to know what runs next, and tools such as debuggers and refactorings handle it poorly. A loop with `break` / `continue`, or an extracted method with `return`, says the same thing in a shape every reviewer reads at a glance.");
                    break;
                case InterpolatedStringExpressionSyntax s when s.Contents.All(p => p is InterpolatedStringTextSyntax) && s.StringStartToken.Text.StartsWith('$') && !s.ToString().Contains('{'):
                    c.Add("pointless-interpolation", Nit, s, "`$` on a string with nothing to interpolate",
                        "The `$` tells a reader to look for `{values}` inside. With none, it is noise, and it usually means a placeholder was planned and forgotten.",
                        s.ToString().Remove(s.ToString().IndexOf('$'), 1), "replace");
                    break;
                case ThrowStatementSyntax { Expression: ObjectCreationExpressionSyntax thrown }: ThrowNew(c, thrown); break;
                case ThrowExpressionSyntax { Expression: ObjectCreationExpressionSyntax thrown2 }: ThrowNew(c, thrown2); break;
            }
        }
        foreach (var unit in Units(c, root)) Nesting(c, unit);
        MultipleEnumeration(c, root);   // the top-level statements; methods are covered in Method
        Duplicates(c, root);
        Comments(c, root);
        MagicNumbers(c, nodes);
        Praise(c, root, nodes, diagnostics, good);
    }

    /// <summary>A placeholder finding that tells Assemble the code could not be parsed (see <see cref="Review"/>).</summary>
    const string NotReviewed = "not-reviewed";

    // ---------------------------------------------------------------- helpers

    static SyntaxNode? Function(SyntaxNode node) => node.Ancestors().FirstOrDefault(a =>
        a is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax);

    static bool IsAsync(SyntaxNode node)
    {
        switch (Function(node))
        {
            case MethodDeclarationSyntax m: return m.Modifiers.Any(SyntaxKind.AsyncKeyword);
            case LocalFunctionStatementSyntax f: return f.Modifiers.Any(SyntaxKind.AsyncKeyword);
            case AnonymousFunctionExpressionSyntax l: return l.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword);
            case null:
                // Top-level statements are an async Main as soon as one of them awaits.
                return node.SyntaxTree.GetRoot().DescendantNodes().OfType<AwaitExpressionSyntax>().Any(a => Function(a) is null);
            default: return false;
        }
    }

    static SyntaxNode? Loop(SyntaxNode node)
    {
        foreach (var a in node.Ancestors())
        {
            if (a is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or ForEachVariableStatementSyntax) return a;
            if (a is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax) return null;
        }
        return null;
    }

    static bool IsTask(ITypeSymbol? t) => t is INamedTypeSymbol { Name: "Task" or "ValueTask" } n && n.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";
    static bool IsFloat(ITypeSymbol? t) => t?.SpecialType is SpecialType.System_Double or SpecialType.System_Single;
    static bool InNamespace(ISymbol? s, string ns) => s?.ContainingNamespace?.ToDisplayString() == ns;
    static bool IsLinq(ISymbol? s) => s is IMethodSymbol { ContainingType.Name: "Enumerable" } && InNamespace(s.ContainingType, "System.Linq");
    static bool HasCountProperty(ITypeSymbol? t) => t is IArrayTypeSymbol
        || (t is INamedTypeSymbol n && n.SpecialType != SpecialType.System_String
            && (n.GetMembers("Count").Any(m => m is IPropertySymbol) || n.AllInterfaces.Any(i => i.Name is "ICollection" or "IReadOnlyCollection")));
    static string CountProperty(ITypeSymbol? t) => t is IArrayTypeSymbol ? "Length" : "Count";

    static ExpressionSyntax Bare(ExpressionSyntax e)
    {
        while (e is ParenthesizedExpressionSyntax p) e = p.Expression;
        return e;
    }

    static string Flat(SyntaxNode n) => string.Join(" ", n.DescendantTokens().Select(t => t.Text));

    static string Pascal(string name)
    {
        var parts = name.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    }

    static string Camel(string name)
    {
        var p = Pascal(name);
        return p.Length == 0 ? name : char.ToLowerInvariant(p[0]) + p[1..];
    }

    // ---------------------------------------------------------------- the compiler's own warnings

    static void CompilerFindings(Cs c, CompilationUnitSyntax root, List<Diagnostic> diagnostics)
    {
        var unusedUsings = new List<UsingDirectiveSyntax>();
        var nulls = 0;
        foreach (var d in diagnostics.OrderBy(d => d.Location.SourceSpan.Start))
        {
            var span = d.Location.SourceSpan;
            if (!c.In(span)) continue;
            var text = c.Tree.GetText().ToString(span);
            switch (d.Id)
            {
                case "CS0168" or "CS0219":
                    c.Add("unused-variable", ShouldFix, root.FindNode(span).FirstAncestorOrSelf<StatementSyntax>()?.Span ?? span, $"`{text}` is never used",
                        "A variable nobody reads makes the next person wonder what it was for, and it is often the trace of a bug: the value was meant to be used and something else was used instead. Teams that build with warnings as errors would not get this past CI.");
                    break;
                case "CS8321":
                    c.Add("unused-variable", ShouldFix, span, $"Local function `{text}` is never called",
                        "Dead code still has to be read, kept compiling and kept in mind. Delete it; version control remembers it if it is ever needed.");
                    break;
                case "CS0169" or "CS0414":
                    c.Add("unused-variable", ShouldFix, span, $"Field `{text}` is never read",
                        "A field nobody reads is state a reader has to keep track of for nothing. Delete it; version control remembers it.");
                    break;
                case "CS0162":
                    c.Add("unreachable-code", ShouldFix, root.FindNode(span).FirstAncestorOrSelf<StatementSyntax>()?.Span ?? span, "This code can never run",
                        "The compiler can prove nothing reaches this statement (it follows a `return`, `throw`, `break` or an always-true condition). Either the code is dead and should go, or the flow above it is not what you meant.");
                    break;
                case "CS4014":
                    c.Add("unawaited-call", MustFix, root.FindNode(span).FirstAncestorOrSelf<StatementSyntax>()?.Span ?? span, "This async call is not awaited",
                        "Without `await` the method carries on before the call has finished, and if the call fails its exception is never observed: the failure is silent. In a web request this is the classic lost write.",
                        "await " + text.TrimEnd(';') + ";", "replace");
                    break;
                case "CS0642":
                    c.Add("likely-bug", MustFix, root.FindNode(span).FirstAncestorOrSelf<StatementSyntax>()?.Parent?.Span ?? span, "Stray `;` makes this statement's body empty",
                        "The `;` right after the condition is the whole body, so the block below always runs. This compiles and passes any test that happens to take the true branch, then fails in production on the other one.");
                    break;
                case "CS0665":
                    c.Add("likely-bug", MustFix, span, "Assignment `=` where a comparison `==` was meant",
                        "This assigns and then tests the assigned value, so the condition does not depend on what the variable held before. Use `==`, or for a bool just the variable itself.");
                    break;
                case "CS1717":
                    c.Add("likely-bug", MustFix, span, "A variable is assigned to itself",
                        "This does nothing. It usually means a parameter and a field share a name and `this.` was forgotten, so the field never gets its value.");
                    break;
                // A using that only repeats one of the dojo's own global usings (System.Text, ...) is needed in a real project.
                case "CS8019" when c.Clean && root.FindNode(span).FirstAncestorOrSelf<UsingDirectiveSyntax>() is { GlobalKeyword.RawKind: 0 } u
                    && !c.GlobalUsings.Contains(u.Name?.ToString() ?? ""):
                    unusedUsings.Add(u);
                    break;
                // Console.ReadLine() is null only at end of input: the first lessons read it before nullability is taught.
                case "CS8602" or "CS8600" or "CS8603" or "CS8604" when c.Clean && !text.Contains("ReadLine")
                    && !Regex.IsMatch(c.Tree.GetText().ToString(c.User), $@"(?<!\?\s*)\b{Regex.Escape(text)}\s*=\s*Console\.ReadLine\(\)") && nulls++ < 2:
                    c.Add("possible-null", ShouldFix, span, $"`{Quote(text)}` may be null here",
                        "The compiler traced a path on which this is null (" + d.GetMessage().TrimEnd('.') + "). A NullReferenceException is the most common production crash in .NET; nullable warnings are how it is caught before release. Check for null, give a default with `??`, or if null is truly impossible say why with a guard that throws.");
                    break;
            }
        }
        if (unusedUsings.Count > 0)
        {
            var names = string.Join(", ", unusedUsings.Take(4).Select(u => $"`{u.Name}`"));
            c.Add("unused-using", Nit, unusedUsings[0], unusedUsings.Count == 1 ? $"Unused using {names}" : $"{unusedUsings.Count} unused usings: {names}",
                "Unused usings are clutter at the top of every file and cause needless merge conflicts. `dotnet format` and every IDE remove them (Ctrl+R, Ctrl+G in Visual Studio).");
        }
    }

    // ---------------------------------------------------------------- methods

    static void Method(Cs c, SyntaxNode decl, SyntaxToken name, SyntaxTokenList modifiers, TypeSyntax returnType, ParameterListSyntax parameters, SyntaxNode? body, bool attributed, bool local)
    {
        var id = name.ValueText;
        // async void: only event handlers may be.
        if (modifiers.Any(SyntaxKind.AsyncKeyword) && returnType is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword }
            && !(parameters.Parameters.Count == 2 && parameters.Parameters[1].Type?.ToString().EndsWith("EventArgs", StringComparison.Ordinal) == true))
        {
            var head = c.Tree.GetText().ToString(TextSpan.FromBounds(decl.SpanStart, parameters.Span.End));
            c.Add("async-void", MustFix, TextSpan.FromBounds(decl.SpanStart, parameters.Span.End), $"`{id}` is `async void`",
                "The caller cannot await an `async void` method, so it cannot know when it finishes, and an exception thrown inside it cannot be caught by the caller: it crashes the process. Return `Task` so callers can await it and failures surface. (Event handlers are the one exception.)",
                Regex.Replace(head, @"\bvoid\b", "Task", RegexOptions.None, TimeSpan.FromSeconds(1)).Split('\n')[0].Trim(), "replace");
        }

        // async with nothing awaited (the compiler's CS1998, which newer compilers no longer report).
        if (modifiers.Any(SyntaxKind.AsyncKeyword) && body is not null && !modifiers.Any(SyntaxKind.OverrideKeyword)
            && !body.DescendantNodesAndSelf().Any(n => (n is AwaitExpressionSyntax || n is ForEachStatementSyntax { AwaitKeyword.RawKind: not 0 }
                || n is LocalDeclarationStatementSyntax { AwaitKeyword.RawKind: not 0 } || n is UsingStatementSyntax { AwaitKeyword.RawKind: not 0 })
                && n.Ancestors().TakeWhile(a => a != body).All(a => a is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax)))
            c.Add("async-without-await", ShouldFix, name.Span, $"`{id}` is marked async but never awaits",
                "`async` with no `await` runs synchronously and still pays for a state machine. Either something should be awaited here (an I/O call using its sync version?), or drop `async` and return the value with `Task.FromResult` / `Task.CompletedTask`.");

        if (!local && !attributed && id.Length > 1 && id != "Main" && (char.IsLower(id[0]) || id.Contains('_')) && !modifiers.Any(SyntaxKind.ExternKeyword))
            c.Add("naming-convention", Nit, name.Span, $"Method `{id}` should be PascalCase",
                "Every .NET library names methods in PascalCase (`ToString`, `TryParse`). Reviewers notice a `camelCase` or `snake_case` method at once, and analyzers (IDE1006) flag it.",
                Pascal(id), "replace");

        if (!local && parameters.Parameters.Count > 5)
            c.Add("too-many-parameters", Nit, parameters, $"`{id}` takes {parameters.Parameters.Count} parameters",
                "Call sites with six or more arguments are easy to get wrong (two ints swapped still compile) and hard to read in a diff. Group the ones that travel together into a small record, or split the method.",
                $"record {Pascal(id)}Options(/* the values that belong together */);\n// then: {id}({Pascal(id)}Options options)");

        if (body is null) return;

        // Long method: lines that hold code, not blank lines or comments.
        if (body is BlockSyntax block)
        {
            var codeLines = block.DescendantTokens().Select(t => c.Tree.GetLineSpan(t.Span).StartLinePosition.Line).Distinct().Count() - 2;
            if (codeLines > 40)
                c.Add("long-method", ShouldFix, TextSpan.FromBounds(decl.SpanStart, parameters.Span.End), $"`{id}` is {codeLines} lines long",
                    "A method this long does several jobs, and a reviewer cannot hold it in their head: bugs hide in the middle. Each chunk that could carry a comment (\"validate\", \"load\", \"total up\") is a method waiting to be extracted, with that comment as its name. Short methods are also the ones you can unit test.");
        }

        // Unused parameters: only where the signature is the learner's own choice.
        var method = c.Model.GetDeclaredSymbol(decl) as IMethodSymbol;
        var fixedSignature = attributed || id == "Main" || modifiers.Any(m => m.Kind() is SyntaxKind.OverrideKeyword or SyntaxKind.VirtualKeyword or SyntaxKind.AbstractKeyword or SyntaxKind.PartialKeyword or SyntaxKind.ExternKeyword)
            || decl is MethodDeclarationSyntax { ExplicitInterfaceSpecifier: not null }
            || method is null || method.ContainingType?.AllInterfaces.SelectMany(i => i.GetMembers()).Any(m => SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(m), method)) == true
            || body.DescendantNodes().OfType<ThrowStatementSyntax>().Any(t => t.Expression?.ToString().Contains("NotImplemented") == true) || body.ToString().Contains("NotImplementedException")
            // Passed somewhere as a delegate: the signature is dictated by the delegate type.
            || c.Tree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.ValueText == id && n.Parent is not InvocationExpressionSyntax
                && !(n.Parent is MemberAccessExpressionSyntax ma && ma.Name == n && ma.Parent is InvocationExpressionSyntax));
        if (!fixedSignature)
        {
            var used = body.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText).ToHashSet();
            foreach (var p in parameters.Parameters)
            {
                var pn = p.Identifier.ValueText;
                if (pn.Length == 0 || pn.StartsWith('_') || used.Contains(pn) || p.Modifiers.Any(SyntaxKind.ThisKeyword) || p.Modifiers.Any(SyntaxKind.OutKeyword)) continue;
                c.Add("unused-parameter", Nit, p, $"Parameter `{pn}` is never used",
                    $"Every caller has to work out a value for `{pn}` and pass it, and nothing happens with it. Either the method is missing logic that should use it, or the parameter should go.");
            }
        }

        if (!local) EmptyInput(c, parameters, body);
        MultipleEnumeration(c, body);
    }

    static readonly string[] ThrowingOnEmpty = ["First", "Last", "Single", "Max", "Min", "Average"];

    /// <summary>A collection or string parameter is indexed at [0] or reduced with First / Max / ... and the method never looks at its size.</summary>
    static void EmptyInput(Cs c, ParameterListSyntax parameters, SyntaxNode body)
    {
        var bodyText = body.ToString();
        foreach (var p in parameters.Parameters)
        {
            var name = p.Identifier.ValueText;
            if (name.Length == 0 || c.Model.GetDeclaredSymbol(p) is not { } symbol) continue;
            var type = symbol.Type;
            var isString = type.SpecialType == SpecialType.System_String;
            var isArray = type is IArrayTypeSymbol;
            var isSequence = type is INamedTypeSymbol nt && (nt.Name == "IEnumerable" || nt.AllInterfaces.Any(i => i.Name == "IEnumerable" && i.IsGenericType));
            if (!isString && !isArray && !isSequence) continue;
            var n = Regex.Escape(name);
            var guarded = Regex.IsMatch(bodyText,
                $@"\b{n}\s*\??\.\s*(Length|Count|LongLength|Any|DefaultIfEmpty|FirstOrDefault|LastOrDefault|SingleOrDefault|StartsWith|EndsWith|Contains|TryGetNonEnumeratedCount)\b|\b{n}\s*(==|!=|is\b)|\b{n}\s*\?|IsNullOr\w+\(\s*{n}\b|ThrowIf\w*\(\s*{n}\b|foreach\s*\([^)]*\bin\s+{n}\b",
                RegexOptions.None, TimeSpan.FromSeconds(1));
            if (guarded) continue;
            foreach (var use in body.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.ValueText == name))
            {
                if (use.Ancestors().TakeWhile(a => a != body).Any(a => a is TryStatementSyntax or AnonymousFunctionExpressionSyntax)) continue;
                string? what = null;
                SyntaxNode at = use;
                if (use.Parent is ElementAccessExpressionSyntax ea && ea.Expression == use && ea.ArgumentList.Arguments.Count == 1
                    && ea.ArgumentList.Arguments[0].Expression.ToString() is "0" or "^1" && (isString || isArray || HasCountProperty(type)))
                {
                    what = $"`{ea}` throws {(isString || isArray ? "IndexOutOfRangeException" : "ArgumentOutOfRangeException")}";
                    at = ea;
                }
                else if (use.Parent is MemberAccessExpressionSyntax ma && ma.Expression == use && ma.Parent is InvocationExpressionSyntax inv
                    && ThrowingOnEmpty.Contains(ma.Name.Identifier.ValueText) && !isString && IsLinq(c.SymbolOf(inv))
                    && (inv.ArgumentList.Arguments.Count == 0 || (ma.Name.Identifier.ValueText is "Max" or "Min" or "Average" && inv.ArgumentList.Arguments.Count == 1)))
                {
                    what = $"`{name}.{ma.Name.Identifier.ValueText}()` throws InvalidOperationException (\"Sequence contains no elements\")";
                    at = inv;
                }
                if (what is null) continue;
                var size = isString || isArray ? $"{name}.Length == 0" : HasCountProperty(type) ? $"{name}.Count == 0" : $"!{name}.Any()";
                c.Add("empty-input", ShouldFix, at, $"What happens when `{name}` is empty?",
                    $"With an empty {(isString ? "string" : "collection")}, {what}. The tests here may never pass one, but real callers will: an empty search result, an empty file, a new customer with no orders. Decide what the method means for empty input and say it in code.",
                    $"if ({size})\n    throw new ArgumentException(\"{name} must not be empty\", nameof({name}));   // or return a sensible default");
                break;
            }
        }
    }

    static readonly HashSet<string> Enumerating = ["Count", "LongCount", "Sum", "Max", "Min", "Average", "Any", "All", "First", "FirstOrDefault", "Last", "LastOrDefault",
        "Single", "SingleOrDefault", "ToList", "ToArray", "ToDictionary", "ToHashSet", "Contains", "Aggregate", "ElementAt", "SequenceEqual", "MaxBy", "MinBy"];

    /// <summary>An IEnumerable&lt;T&gt; parameter, or a local holding a lazy query, that is run to completion more than once.</summary>
    static void MultipleEnumeration(Cs c, SyntaxNode body)
    {
        var candidates = new Dictionary<ISymbol, bool>(SymbolEqualityComparer.Default);   // symbol -> is a parameter
        if (body.Parent is { } owner && c.Model.GetDeclaredSymbol(owner) is IMethodSymbol method)
            foreach (var p in method.Parameters)
                if (p.Type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T) candidates[p] = true;
        foreach (var v in body.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (Function(v) != body.Parent || v.Initializer?.Value is not InvocationExpressionSyntax init) continue;
            if (init.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: var called } && called.StartsWith("To", StringComparison.Ordinal)) continue;
            if (c.Model.GetDeclaredSymbol(v) is ILocalSymbol local && local.Type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                candidates[local] = false;
        }
        if (candidates.Count == 0) return;

        var uses = new Dictionary<ISymbol, List<SyntaxNode>>(SymbolEqualityComparer.Default);
        foreach (var id in body.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (!candidates.Keys.Any(k => k.Name == id.Identifier.ValueText) || Function(id) != body.Parent) continue;
            var enumerates = (id.Parent is ForEachStatementSyntax fe && fe.Expression == id)
                || (id.Parent is MemberAccessExpressionSyntax ma && ma.Expression == id && ma.Parent is InvocationExpressionSyntax && Enumerating.Contains(ma.Name.Identifier.ValueText));
            if (!enumerates || c.SymbolOf(id) is not { } symbol || !candidates.ContainsKey(symbol)) continue;
            if (!uses.TryGetValue(symbol, out var list)) uses[symbol] = list = [];
            list.Add(id.Parent is ForEachStatementSyntax ? id : id.Parent!.Parent!);
        }
        foreach (var (symbol, list) in uses)
        {
            if (list.Count < 2 || Exclusive(list[0], list[1])) continue;
            // Reassigned between the uses: not the same sequence any more.
            if (body.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a => a.Left is IdentifierNameSyntax l && l.Identifier.ValueText == symbol.Name)) continue;
            var isParameter = candidates[symbol];
            c.Add("multiple-enumeration", ShouldFix, list[1], $"`{symbol.Name}` is enumerated a second time here",
                isParameter
                    ? $"`{symbol.Name}` is an `IEnumerable<T>`: the caller may pass a lazy query (a database query, lines of a file, a generator), and each pass over it runs the whole thing again. That is double the work at best, and at worst two different answers. First pass is on line {c.Line(list[0].SpanStart)}."
                    : $"`{symbol.Name}` holds a LINQ query, not its results: it runs again from the start every time it is enumerated (first on line {c.Line(list[0].SpanStart)}). Keep the results instead.",
                isParameter ? $"var items = {symbol.Name}.ToList();   // one pass; use items from here on" : $"// where {symbol.Name} is declared: add .ToList() (or .ToArray()) to run the query once");
        }
    }

    /// <summary>Are these two nodes in branches that can never both run (if / else, switch sections, ?: arms)?</summary>
    static bool Exclusive(SyntaxNode a, SyntaxNode b)
    {
        var common = a.Ancestors().FirstOrDefault(x => x.Span.Contains(b.Span));
        return common switch
        {
            IfStatementSyntax i => i.Else is not null && i.Statement.Span.Contains(a.Span) != i.Statement.Span.Contains(b.Span) && !i.Condition.Span.Contains(a.Span) && !i.Condition.Span.Contains(b.Span),
            SwitchStatementSyntax or SwitchExpressionSyntax => true,
            ConditionalExpressionSyntax q => !q.Condition.Span.Contains(a.Span) && !q.Condition.Span.Contains(b.Span),
            _ => false,
        };
    }

    // ---------------------------------------------------------------- exceptions

    static void Catch(Cs c, CatchClauseSyntax k)
    {
        var typeName = k.Declaration?.Type.ToString();
        var general = k.Declaration is null || typeName is "Exception" or "System.Exception";
        var variable = k.Declaration?.Identifier.ValueText is { Length: > 0 } v ? v : null;
        var statements = k.Block.Statements;
        var commented = k.Block.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia));
        var head = TextSpan.FromBounds(k.SpanStart, k.Block.OpenBraceToken.Span.End);

        if (statements.Count == 0)
        {
            // A filter (`when (attempt < max)`) is the decision written down: the retry-loop idiom.
            if (commented || k.Filter is not null) return;   // an empty catch with the reason written in it is a decision, not an accident
            c.Add("empty-catch", general ? MustFix : ShouldFix, k, general ? "Empty catch: every failure disappears without a trace" : $"Empty catch: a {typeName} disappears without a trace",
                "When this fails in production nobody will know: no log line, no error, just wrong results later and far from the cause. Catch only what you can handle, and at the very least log it. If ignoring it really is right, say why in a comment so the next reader does not have to guess.",
                $"catch ({(general ? "IOException" : typeName)} ex){(general ? "   // the specific failure you expect" : "")}\n{{\n    logger.LogWarning(ex, \"What was being attempted\");\n}}");
            return;
        }

        var throws = k.Block.DescendantNodes().Where(n => n is ThrowStatementSyntax or ThrowExpressionSyntax)
            .Where(n => n.Ancestors().TakeWhile(a => a != k).All(a => a is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax and not CatchClauseSyntax)).ToList();

        foreach (var t in throws.OfType<ThrowStatementSyntax>())
            if (variable is not null && t.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == variable)
                c.Add("throw-ex", MustFix, t, $"`throw {variable};` throws away the original stack trace",
                    "Rethrowing the caught variable restarts the stack trace at this line, so the log shows the catch block instead of the line that actually failed. That turns a five-minute diagnosis into an afternoon. A bare `throw;` rethrows the same exception with its trace intact.",
                    "throw;", "replace");

        if (statements.Count == 1 && statements[0] is ThrowStatementSyntax { Expression: null } && k.Filter is null && k.Parent is TryStatementSyntax { Catches.Count: 1 })
        {
            c.Add("rethrow-only", Nit, head, "This catch only rethrows",
                "A catch block whose whole body is `throw;` does exactly what having no catch does, with more code. Remove the try/catch (keep a `finally` if there is one), or do something useful here first, such as logging with context.");
            return;
        }

        var usesVariable = variable is not null && k.Block.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.ValueText == variable);
        if (general && k.Filter is null && throws.Count == 0 && !usesVariable)
            c.Add("swallowed-exception", ShouldFix, head, "Catches every exception and drops the details",
                "This catches everything (a typo'd key, a null reference, out of memory) and carries on without recording what happened. The bug it hides will show up later as wrong data, with nothing in the logs pointing here. Catch the specific exception you expect, and log or rethrow the rest.",
                "catch (FormatException ex)   // the failure you actually expect\n{\n    logger.LogWarning(ex, \"What was being attempted\");\n    // handle it\n}");

        foreach (var t in throws)
        {
            var created = t switch { ThrowStatementSyntax s => s.Expression, ThrowExpressionSyntax e => e.Expression, _ => null } as ObjectCreationExpressionSyntax;
            if (created is null) continue;
            var passesOriginal = variable is not null && created.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.ValueText == variable);
            if (passesOriginal) continue;
            // Only where the new exception could have carried it: a message-only call of a type that has an (…, Exception inner) constructor.
            if ((created.ArgumentList?.Arguments.Count ?? 0) > 1 || c.TypeOf(created) is not INamedTypeSymbol thrownType
                || !thrownType.Constructors.Any(ctor => ctor.Parameters.Length == 2 && ctor.Parameters[1].Type.Name == "Exception")) continue;
            var args = created.ArgumentList?.Arguments.ToString() ?? "";
            var ex = variable ?? "ex";
            c.Add("lost-inner-exception", ShouldFix, t, "The original exception is lost",
                "Wrapping an exception in a clearer one is good, but without the original as `innerException` the log no longer says what really went wrong or where. Pass the caught exception along: every logger prints the whole chain.",
                (variable is null ? $"catch ({typeName ?? "Exception"} {ex})\n…\n" : "") + $"throw new {created.Type}({(args.Length > 0 ? args + ", " : "\"what failed\", ")}{ex});");
        }
    }

    static void ThrowNew(Cs c, ObjectCreationExpressionSyntax thrown)
    {
        if (thrown.Type.ToString() is not ("Exception" or "System.Exception")) return;
        if (c.TypeOf(thrown) is { } t && !(t.Name == "Exception" && InNamespace(t, "System"))) return;
        c.Add("throw-base-exception", ShouldFix, thrown, "`throw new Exception(...)` is too general to catch",
            "A caller who wants to handle this failure has to `catch (Exception)`, which also catches every unrelated bug. Throw the type that says what went wrong: `ArgumentException` / `ArgumentOutOfRangeException` for bad input, `InvalidOperationException` for a wrong state, `KeyNotFoundException`, or your own exception type for a domain failure.",
            thrown.ToString().Replace("new System.Exception", "new InvalidOperationException").Replace("new Exception", "new InvalidOperationException") + "   // or ArgumentException for bad input");
    }

    // ---------------------------------------------------------------- expressions

    static readonly HashSet<string> NoDisposeNeeded = ["MemoryStream", "StringReader", "StringWriter", "Task", "HttpClient", "DataTable", "DataSet", "CancellationTokenRegistration", "SemaphoreSlim", "ManualResetEventSlim"];
    static readonly HashSet<string> LosesData = ["StreamWriter", "FileStream", "BinaryWriter", "Utf8JsonWriter", "ZipArchive", "GZipStream", "BufferedStream"];

    static void Creation(Cs c, ObjectCreationExpressionSyntax o)
    {
        var typeName = (o.Type as GenericNameSyntax)?.Identifier.ValueText ?? o.Type.ToString().Split('.')[^1];
        if (typeName is "HttpClient" && Loop(o) is not null)
            c.Add("httpclient-in-loop", ShouldFix, o, "A new HttpClient for every iteration",
                "Each `HttpClient` opens its own connections, and disposing it leaves the sockets in TIME_WAIT for minutes: under load the machine runs out of ports (socket exhaustion), a well-known production outage. Create one and reuse it; in ASP.NET Core get it from `IHttpClientFactory`.",
                "var client = new HttpClient();   // once, outside the loop (or injected)");
        if (typeName is "Random" && Loop(o) is not null && (o.ArgumentList?.Arguments.Count ?? 0) == 0)
            c.Add("random-in-loop", Nit, o, "A new Random for every iteration",
                "Allocating a generator per iteration is wasted work, and on .NET Framework instances created in the same tick return the same numbers. Use the shared thread-safe instance.",
                "Random.Shared", "replace");
    }

    static void Local(Cs c, LocalDeclarationStatementSyntax ld)
    {
        foreach (var v in ld.Declaration.Variables)
        {
            var name = v.Identifier.ValueText;
            if (name.Length == 0) continue;
            var isConst = ld.Modifiers.Any(SyntaxKind.ConstKeyword);
            // Casing.
            if (!isConst && name.Any(char.IsLetter) && (char.IsUpper(name[0]) || name.TrimStart('_').Contains('_')))
                c.Add("naming-convention", Nit, v.Identifier.Span, $"Local `{name}` should be camelCase",
                    "In C#, locals and parameters are camelCase; PascalCase means a type, method or property. A local that looks like a property makes a reader look for a declaration that is not there.",
                    Camel(name), "replace");
            // Names that say nothing.
            else if (name.Length == 1 && char.IsLetter(name[0]) && !"ijkxyzn".Contains(name[0]) && (ld.Parent is GlobalStatementSyntax ? ld.Parent.Parent : ld.Parent) is { } scope)
            {
                var last = scope.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name).Select(t => c.Line(t.SpanStart)).DefaultIfEmpty(0).Max();
                if (last - c.Line(v.SpanStart) >= 6)
                    c.Add("unclear-name", Nit, v.Identifier.Span, $"`{name}` says nothing about what it holds",
                        $"`{name}` is used {last - c.Line(v.SpanStart)} lines further down: by then a reader has to scroll back to find out what it is. One-letter names are fine for a loop index or a two-line lambda; anything that lives longer should be named after what it holds.",
                        BetterName(c, v) is { } better ? better : null, "replace");
            }
            else if (Placeholder.IsMatch(name))
                c.Add("unclear-name", Nit, v.Identifier.Span, $"`{name}` is a placeholder, not a name",
                    "Names such as `foo`, `tmp2` or `thing` survive from a first draft. In review the question is always \"what is it?\": name it after what it holds and the comment explaining it becomes unnecessary.");
            else if (Hungarian.IsMatch(name))
                c.Add("unclear-name", Nit, v.Identifier.Span, $"`{name}` carries its type in its name",
                    "Hungarian prefixes (`str`, `int`, `lst`) repeat what the compiler and the IDE already show, and go stale when the type changes. .NET naming guidelines say to name a variable after its meaning, not its type.",
                    Camel(Hungarian.Replace(name, "")), "replace");
        }
        MissingDispose(c, ld);
    }

    static readonly Regex Placeholder = new(@"^(foo|bar|baz|qux|thing|stuff|blah|asdf|tmp\d+|temp\d+|var\d+|data\d+|myVar|myVariable|aaa|xxx)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Hungarian = new(@"^(str|int|lst|arr|obj|dbl|bln|dict)(?=[A-Z])", RegexOptions.CultureInvariant);

    static string? BetterName(Cs c, VariableDeclaratorSyntax v)
    {
        var type = c.Model.GetDeclaredSymbol(v) is ILocalSymbol l ? l.Type : null;
        return type switch
        {
            null or IErrorTypeSymbol => null,
            { SpecialType: SpecialType.System_String } => v.Initializer?.Value.ToString().Contains("ReadLine") == true ? "line" : "text",
            { Name: "StringBuilder" } => "builder",
            { Name: "Dictionary" } => "lookup",
            { Name: "List" } or IArrayTypeSymbol => "items",
            { Name: "HashSet" } => "seen",
            { Name: "Random" } => "random",
            { Name: "Stopwatch" } => "stopwatch",
            _ => null,
        };
    }

    static void MissingDispose(Cs c, LocalDeclarationStatementSyntax ld)
    {
        if (!ld.UsingKeyword.IsKind(SyntaxKind.None) || ld.Declaration.Variables.Count != 1 || ld.Parent is not (BlockSyntax or GlobalStatementSyntax or SwitchSectionSyntax)) return;
        var v = ld.Declaration.Variables[0];
        if (v.Initializer?.Value is not { } init) return;
        var creates = init is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax
            || (init is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "File" }, Name.Identifier.ValueText: "OpenRead" or "OpenText" or "OpenWrite" or "Open" or "Create" or "CreateText" or "AppendText" } });
        if (!creates || c.Model.GetDeclaredSymbol(v) is not ILocalSymbol local) return;
        var type = local.Type;
        if (type is IErrorTypeSymbol || NoDisposeNeeded.Contains(type.Name)) return;
        if (!type.AllInterfaces.Any(i => i.Name == "IDisposable" && InNamespace(i, "System"))) return;
        var name = local.Name;
        var scope = ld.Parent is GlobalStatementSyntax ? ld.Parent.Parent! : ld.Parent!;
        foreach (var id in scope.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.ValueText == name))
        {
            // Disposed by hand, handed to someone else, returned or stored: ownership is not clearly here.
            if (id.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Dispose" or "DisposeAsync" or "Close" }) return;
            if (id.Parent is ArgumentSyntax or ReturnStatementSyntax or UsingStatementSyntax or EqualsValueClauseSyntax or ArrowExpressionClauseSyntax or YieldStatementSyntax or AwaitExpressionSyntax) return;
            if (id.Parent is AssignmentExpressionSyntax a && a.Right == id) return;
            if (id.Parent is InitializerExpressionSyntax or CollectionElementSyntax or ExpressionElementSyntax) return;
        }
        var loses = LosesData.Contains(type.Name);
        c.Add("missing-dispose", loses ? MustFix : ShouldFix, ld, $"`{name}` is never disposed",
            loses
                ? $"`{type.Name}` buffers what you write: without `Dispose` the last bytes may never reach the file, and the file stays locked until the garbage collector gets round to it. If an exception is thrown in between, even a `Close()` at the end is skipped. `using` disposes it on every path."
                : $"`{type.Name}` holds something the runtime does not manage (a file handle, a socket, a timer). Without `Dispose` it is released only when the garbage collector happens to run, so under load the process runs out of handles or connections. `using` releases it at the end of the scope, also when an exception is thrown.",
            "using " + ld.ToString().Trim(), "replace");
    }

    static void MemberAccess(Cs c, MemberAccessExpressionSyntax ma)
    {
        if (ma.Name.Identifier.ValueText != "Result" || ma.Parent is InvocationExpressionSyntax) return;
        if (c.TypeOf(ma.Expression) is not INamedTypeSymbol { IsGenericType: true } t || !IsTask(t)) return;
        // After `await Task.WhenAll(...)` the tasks are complete and .Result is a plain read.
        var scope = Function(ma) is { } f ? f : ma.SyntaxTree.GetRoot();
        if (scope.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.ValueText is "WhenAll" or "WhenAny" or "IsCompleted" or "IsCompletedSuccessfully")) return;
        Blocking(c, ma, ma.Expression, ".Result");
    }

    static void Blocking(Cs c, ExpressionSyntax whole, ExpressionSyntax task, string how)
    {
        var inAsync = IsAsync(whole);
        c.Add("blocking-async", inAsync ? MustFix : ShouldFix, whole, $"`{how}` blocks the thread until the task finishes",
            (inAsync ? "This method is already async, so there is nothing to gain from blocking: " : "")
            + "Blocking on a Task holds a thread doing nothing while the work completes. In UI and classic ASP.NET code it deadlocks outright; in ASP.NET Core it starves the thread pool under load, which shows up as timeouts across the whole service. It also wraps any failure in an AggregateException. `await` frees the thread and rethrows the real exception."
            + (inAsync ? "" : " That means making this method `async` and awaiting it from its callers too (\"async all the way\")."),
            "await " + task, "replace");
    }

    static void Invocation(Cs c, InvocationExpressionSyntax inv)
    {
        if (inv.Expression is not MemberAccessExpressionSyntax ma) return;
        var name = ma.Name.Identifier.ValueText;
        var args = inv.ArgumentList.Arguments;

        if (name == "Wait" && args.Count == 0 && IsTask(c.TypeOf(ma.Expression))) Blocking(c, inv, ma.Expression, ".Wait()");
        if (name == "GetResult" && args.Count == 0 && ma.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } awaiter }
            && IsTask(c.TypeOf(awaiter.Expression)))
            Blocking(c, inv, awaiter.Expression, ".GetAwaiter().GetResult()");

        if (name == "Sleep" && ma.Expression.ToString() is "Thread" or "System.Threading.Thread" && IsAsync(inv))
            c.Add("thread-sleep-async", ShouldFix, inv, "`Thread.Sleep` blocks a thread inside async code",
                "`Thread.Sleep` holds the thread for the whole wait. In async code that thread belongs to the pool and could be serving other requests; under load this is how a service stops responding. `Task.Delay` waits without holding a thread (and takes a CancellationToken).",
                $"await Task.Delay({args})", "replace");

        // xs.Where(p).First()  ->  xs.First(p)
        if (args.Count == 0 && name is "First" or "FirstOrDefault" or "Single" or "SingleOrDefault" or "Any" or "Count" or "Last" or "LastOrDefault"
            && ma.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Where" } whereCall, ArgumentList.Arguments: { Count: 1 } whereArgs }
            && whereArgs[0].Expression is SimpleLambdaExpressionSyntax or ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 }
            && IsLinq(c.SymbolOf(inv)) && c.TypeOf(whereCall.Expression) is { } source && !source.AllInterfaces.Any(i => i.Name == "IQueryable") && source.Name != "IQueryable"
            && !(inv.Parent is BinaryExpressionSyntax && name == "Count"))
            c.Add("where-terminal", Nit, TextSpan.FromBounds(whereCall.Name.SpanStart, inv.Span.End), $"`Where(...).{name}()` can be `{name}(...)`",
                $"`{name}` takes the condition itself. One call instead of two reads more directly and skips an iterator allocation; analyzers suggest the same (CA1827 / IDE0120 family).",
                $"{name}({whereArgs})", "replace");

        // list.Count()  ->  list.Count
        if (name == "Count" && args.Count == 0 && inv.Parent is not BinaryExpressionSyntax && IsLinq(c.SymbolOf(inv)) && c.TypeOf(ma.Expression) is { } recv && HasCountProperty(recv))
            c.Add("count-property", Nit, inv, $"`Count()` on a collection that has `{CountProperty(recv)}`",
                $"`{ma.Expression}` already knows its size: the `{CountProperty(recv)}` property is a field read. `Count()` is the LINQ method for sequences that have to be walked; here it only adds a type check and a call (CA1829).",
                $"{ma.Expression}.{CountProperty(recv)}", "replace");
    }

    static void Binary(Cs c, BinaryExpressionSyntax b)
    {
        var kind = b.Kind();
        var equality = kind is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression;
        var left = Bare(b.Left);
        var right = Bare(b.Right);

        if (equality)
        {
            // x == double.NaN is always false.
            if (new[] { left, right }.FirstOrDefault(e => e is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "NaN" }) is { } nan)
            {
                var other = nan == left ? right : left;
                var typeName = ((MemberAccessExpressionSyntax)nan).Expression.ToString();
                c.Add("nan-compare", MustFix, b, "Comparing with NaN is always false",
                    "NaN is not equal to anything, including itself, so `== NaN` is false for every value and `!= NaN` is true for every value. The check never does what it says.",
                    (kind == SyntaxKind.NotEqualsExpression ? "!" : "") + $"{typeName}.IsNaN({other})", "replace");
                return;
            }
            // Floating-point equality.
            var lt = c.TypeOf(left);
            var rt = c.TypeOf(right);
            if ((IsFloat(lt) || IsFloat(rt)) && lt is not null && rt is not null
                && !IsZero(c, left) && !IsZero(c, right) && !(left is LiteralExpressionSyntax && right is LiteralExpressionSyntax) && !Rounds(left) && !Rounds(right))
            {
                c.Add("float-equality", ShouldFix, b, "`==` on floating-point values",
                    "`double` and `float` store most decimal fractions approximately: `0.1 + 0.2 == 0.3` is false. An equality test works in the test with round numbers and fails on real data. Compare within a tolerance, or use `decimal` when the values are money.",
                    $"Math.Abs({b.Left} - {b.Right}) {(kind == SyntaxKind.EqualsExpression ? "<" : ">=")} 1e-9", "replace");
                return;
            }
            // flag == true
            if (new[] { left, right }.FirstOrDefault(e => e.IsKind(SyntaxKind.TrueLiteralExpression) || e.IsKind(SyntaxKind.FalseLiteralExpression)) is { } literal)
            {
                var other = literal == left ? b.Right : b.Left;
                if (c.TypeOf(other)?.SpecialType == SpecialType.System_Boolean)
                {
                    var positive = literal.IsKind(SyntaxKind.TrueLiteralExpression) == (kind == SyntaxKind.EqualsExpression);
                    var simple = Bare(other) is IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax;
                    c.Add("bool-compare", Nit, b, $"`{b.OperatorToken.Text} {literal}` on a bool",
                        "A bool is already a condition. Comparing it with `true` or `false` adds a step the reader has to undo; with a well-named bool the plain form reads as a sentence.",
                        positive ? other.ToString() : simple ? "!" + other : $"!({other})", "replace");
                    return;
                }
            }
            // a.ToLower() == b.ToLower()
            static bool Lowered(ExpressionSyntax e) => e is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ToLower" or "ToUpper" or "ToLowerInvariant" or "ToUpperInvariant" }, ArgumentList.Arguments.Count: 0 };
            static string Unlowered(ExpressionSyntax e) => Lowered(e) ? ((MemberAccessExpressionSyntax)((InvocationExpressionSyntax)e).Expression).Expression.ToString() : e.ToString();
            if ((Lowered(left) && (Lowered(right) || right.IsKind(SyntaxKind.StringLiteralExpression))) || (Lowered(right) && left.IsKind(SyntaxKind.StringLiteralExpression)))
            {
                c.Add("tolower-compare", ShouldFix, b, "Case-insensitive comparison by changing case",
                    "`ToLower()` allocates a new string on each side just to compare, and its result depends on the machine's culture: in a Turkish locale `\"TITLE\".ToLower()` is not `\"title\"`, a bug that only appears on some customers' servers. Say what you mean with a `StringComparison`.",
                    (kind == SyntaxKind.NotEqualsExpression ? "!" : "") + $"string.Equals({Unlowered(left)}, {Unlowered(right)}, StringComparison.OrdinalIgnoreCase)", "replace");
                return;
            }
        }

        // xs.Count() > 0
        if (kind is SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression or SyntaxKind.NotEqualsExpression or SyntaxKind.EqualsExpression or SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression
            && left is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Count" } cm } count && count.ArgumentList.Arguments.Count <= 1
            && right is LiteralExpressionSyntax { Token.Value: int n } && IsLinq(c.SymbolOf(count)))
        {
            bool? any = (kind, n) switch
            {
                (SyntaxKind.GreaterThanExpression, 0) or (SyntaxKind.GreaterThanOrEqualExpression, 1) or (SyntaxKind.NotEqualsExpression, 0) => true,
                (SyntaxKind.EqualsExpression, 0) or (SyntaxKind.LessThanExpression, 1) or (SyntaxKind.LessThanOrEqualExpression, 0) => false,
                _ => null,
            };
            if (any is not { } wantsAny) return;
            var recv = c.TypeOf(cm.Expression);
            if (count.ArgumentList.Arguments.Count == 0 && HasCountProperty(recv))
                c.Add("count-property", Nit, b, $"`Count()` on a collection that has `{CountProperty(recv)}`",
                    $"`{cm.Expression}` already knows its size: use the `{CountProperty(recv)}` property (a field read) instead of the LINQ method (CA1829).",
                    $"{cm.Expression}.{CountProperty(recv)} {b.OperatorToken.Text} {n}", "replace");
            else
                c.Add("count-any", ShouldFix, b, "`Count()` walks everything just to learn whether there is anything",
                    "`Count()` on a sequence visits every element; on a million rows (or an EF query, a `SELECT COUNT(*)`) that is real work thrown away. `Any()` stops at the first element. It also says what you mean: \"is there one?\" (CA1827).",
                    (wantsAny ? "" : "!") + $"{cm.Expression}.Any({count.ArgumentList.Arguments})", "replace");
        }
    }

    /// <summary>Math.Floor(x) == x and friends: an exact test on purpose.</summary>
    static bool Rounds(ExpressionSyntax e) => e is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Floor" or "Ceiling" or "Round" or "Truncate" } };

    static bool IsZero(Cs c, ExpressionSyntax e) => c.Model.GetConstantValue(e) is { HasValue: true, Value: var v } && v is IConvertible conv && SafeDouble(conv) == 0;

    static double? SafeDouble(IConvertible v)
    {
        try { return v is string or bool or char ? null : v.ToDouble(System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
    }

    static void Assignment(Cs c, AssignmentExpressionSyntax a)
    {
        // text += ... in a loop
        if (a.Left is not IdentifierNameSyntax target) return;
        var appends = a.IsKind(SyntaxKind.AddAssignmentExpression)
            || (a.IsKind(SyntaxKind.SimpleAssignmentExpression) && LeftMost(a.Right) is IdentifierNameSyntax first && first.Identifier.ValueText == target.Identifier.ValueText && a.Right is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression });
        if (!appends || Loop(a) is not { } loop) return;
        if (c.SymbolOf(target) is not (ILocalSymbol or IParameterSymbol) || c.TypeOf(target)?.SpecialType != SpecialType.System_String) return;
        var symbol = c.SymbolOf(target)!;
        if (symbol.DeclaringSyntaxReferences.FirstOrDefault() is not { } decl || loop.Span.Contains(decl.Span)) return;
        var name = target.Identifier.ValueText;
        if (c.Findings.Any(f => f.Rule == "string-concat-loop" && f.Title.Contains($"`{name}`"))) return;
        c.Add("string-concat-loop", ShouldFix, a, $"`{name}` is rebuilt on every pass of the loop",
            $"Strings are immutable: each `+=` copies everything built so far into a new string. For n items that is n copies of growing length, so the loop is O(n²). It is invisible with ten items and takes seconds with a hundred thousand log lines. `StringBuilder` appends in place; for a simple separator `string.Join` is shorter still.",
            $"var builder = new StringBuilder();\n// in the loop:\nbuilder.Append(...);\n// after it:\nstring {name} = builder.ToString();");
    }

    static ExpressionSyntax LeftMost(ExpressionSyntax e)
    {
        while (Bare(e) is BinaryExpressionSyntax b) e = b.Left;
        return Bare(e);
    }

    // ---------------------------------------------------------------- declarations

    static void Field(Cs c, FieldDeclarationSyntax f)
    {
        if (!f.Modifiers.Any(SyntaxKind.PublicKeyword) || f.Modifiers.Any(m => m.Kind() is SyntaxKind.ConstKeyword or SyntaxKind.ReadOnlyKeyword)) return;
        if (f.Parent is StructDeclarationSyntax || f.AttributeLists.Count > 0) return;
        var v = f.Declaration.Variables[0];
        var isStatic = f.Modifiers.Any(SyntaxKind.StaticKeyword);
        c.Add("public-field", ShouldFix, f, $"Public field `{v.Identifier.ValueText}` can be changed by anyone",
            "Any code anywhere can set this to anything, so the class cannot keep its own data valid, and you cannot add validation or change how it is stored later without breaking every caller (fields and properties are not binary compatible, and serializers and data binding look for properties). The .NET design guidelines say: no public instance fields.",
            $"public {(isStatic ? "static " : "")}{f.Declaration.Type} {Pascal(v.Identifier.ValueText)} {{ get; set; }}{(v.Initializer is { } init ? " " + init + ";" : "")}   // or {{ get; }} / {{ get; private set; }} / init", "replace");
    }

    static void ParameterName(Cs c, ParameterSyntax p)
    {
        var name = p.Identifier.ValueText;
        if (name.Length < 2 || !name.Any(char.IsLetter)) return;
        // Positional record parameters are properties (PascalCase); lambda parameters follow their own habits.
        if (p.Parent is AnonymousFunctionExpressionSyntax || p.Parent?.Parent is RecordDeclarationSyntax or AnonymousFunctionExpressionSyntax) return;
        if (char.IsUpper(name[0]) || name.TrimStart('_').Contains('_'))
            c.Add("naming-convention", Nit, p.Identifier.Span, $"Parameter `{name}` should be camelCase",
                "In C#, parameters are camelCase. Named arguments (`Send(to: address)`) and every generated doc show these names to callers, so they are part of the public face of the method.",
                Camel(name), "replace");
    }

    static void TypeName(Cs c, BaseTypeDeclarationSyntax t)
    {
        var name = t.Identifier.ValueText;
        if (name.Length == 0) return;
        if (char.IsLower(name[0]) || name.Contains('_'))
            c.Add("naming-convention", Nit, t.Identifier.Span, $"Type `{name}` should be PascalCase",
                "Types are PascalCase in .NET without exception. A lowercase type name reads as a variable or keyword in every expression that uses it.",
                Pascal(name), "replace");
        else if (t is InterfaceDeclarationSyntax && !(name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1])))
            c.Add("naming-convention", Nit, t.Identifier.Span, $"Interface `{name}` should start with `I`",
                "Interfaces start with `I` in .NET (`IDisposable`, `IEnumerable`). It is how a reader knows, at the point of use, that a type is a contract and not an implementation.",
                "I" + name, "replace");
    }

    // ---------------------------------------------------------------- statements

    static void If(Cs c, IfStatementSyntax i)
    {
        static StatementSyntax? Only(StatementSyntax? s) => s is BlockSyntax { Statements.Count: 1 } b ? b.Statements[0] : s is BlockSyntax ? null : s;
        static bool? BoolReturn(StatementSyntax? s) => Only(s) is ReturnStatementSyntax { Expression: LiteralExpressionSyntax lit }
            ? lit.IsKind(SyntaxKind.TrueLiteralExpression) ? true : lit.IsKind(SyntaxKind.FalseLiteralExpression) ? false : null : null;

        // if (x) return true; else return false;   and   if (x) return true; return false;
        if (i.Parent is not ElseClauseSyntax && BoolReturn(i.Statement) is { } whenTrue)
        {
            StatementSyntax? other = i.Else?.Statement;
            var end = i.Span.End;
            if (other is null && i.Parent is BlockSyntax block && block.Statements.IndexOf(i) is var at && at + 1 < block.Statements.Count)
            {
                other = block.Statements[at + 1];
                end = other.Span.End;
            }
            if (BoolReturn(other) is { } whenFalse && whenFalse != whenTrue)
            {
                var cond = i.Condition.ToString();
                var simple = Bare(i.Condition) is IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax;
                c.Add("bool-return", Nit, TextSpan.FromBounds(i.SpanStart, end), "The condition already is the answer",
                    "`if (condition) return true; else return false;` spells out what the condition already says. Returning it directly is one line instead of four or more, with nothing to get the wrong way round.",
                    whenTrue ? $"return {cond};" : simple ? $"return !{cond};" : $"return !({cond});");
                return;
            }
        }

        // if and else with the same body.
        if (i.Else is { Statement: var elseBody } && elseBody is not IfStatementSyntax && Flat(i.Statement) is { Length: > 6 } a && a.Trim('{', '}', ' ') == Flat(elseBody).Trim('{', '}', ' ') && a.Trim('{', '}', ' ').Length > 0)
            c.Add("identical-branches", ShouldFix, TextSpan.FromBounds(i.SpanStart, i.CloseParenToken.Span.End), "Both branches do exactly the same thing",
                "The `if` and the `else` run identical code, so the condition changes nothing. Either one branch was copied and never edited (a bug), or the test is not needed at all.");

        // if (d.ContainsKey(k)) ... d[k] ...
        foreach (var call in i.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ContainsKey" } ck || call.ArgumentList.Arguments.Count != 1) continue;
            if (call.Ancestors().TakeWhile(x => x != i).Any(x => x.IsKind(SyntaxKind.LogicalNotExpression) || x.IsKind(SyntaxKind.LogicalOrExpression))) continue;
            if (c.TypeOf(ck.Expression) is not { } dictType || !(dictType.Name.Contains("Dictionary") || dictType.AllInterfaces.Any(x => x.Name is "IDictionary" or "IReadOnlyDictionary"))) continue;
            var dict = Flat(ck.Expression);
            var key = Flat(call.ArgumentList.Arguments[0].Expression);
            var reads = i.Statement.DescendantNodes().OfType<ElementAccessExpressionSyntax>()
                .Where(e => Flat(e.Expression) == dict && e.ArgumentList.Arguments.Count == 1 && Flat(e.ArgumentList.Arguments[0].Expression) == key).ToList();
            if (reads.Count == 0) continue;
            var written = reads.Any(e => (e.Parent is AssignmentExpressionSyntax asg && asg.Left == e) || e.Parent is PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression });
            if (written) continue;
            c.Add("containskey-indexer", Nit, call, "`ContainsKey` then the indexer looks the key up twice",
                "The dictionary hashes the key and searches its bucket once for `ContainsKey` and again for `[...]`. `TryGetValue` does both in one lookup and hands you the value; it is the idiom reviewers expect (CA1854).",
                $"if ({dict.Replace(" ", "")}.TryGetValue({call.ArgumentList.Arguments[0]}, out var value))\n{{\n    // use value instead of {reads[0]}\n}}");
            break;
        }
    }

    static void Conditional(Cs c, ConditionalExpressionSyntax q)
    {
        // cond ? true : false
        if (Bare(q.WhenTrue) is LiteralExpressionSyntax t && Bare(q.WhenFalse) is LiteralExpressionSyntax f
            && (t.IsKind(SyntaxKind.TrueLiteralExpression) || t.IsKind(SyntaxKind.FalseLiteralExpression)) && (f.IsKind(SyntaxKind.TrueLiteralExpression) || f.IsKind(SyntaxKind.FalseLiteralExpression)) && t.Kind() != f.Kind())
        {
            c.Add("bool-return", Nit, q, "The condition already is the answer",
                "`condition ? true : false` is the condition itself with extra steps.",
                t.IsKind(SyntaxKind.TrueLiteralExpression) ? q.Condition.ToString() : $"!({q.Condition})", "replace");
            return;
        }
        // A ?: inside a ?: (report the outermost once).
        static bool IsNested(SyntaxNode n) => n.Ancestors().TakeWhile(a => a is ExpressionSyntax and not AnonymousFunctionExpressionSyntax and not InvocationExpressionSyntax).Any(a => a is ConditionalExpressionSyntax);
        if (!IsNested(q) && q.DescendantNodes().OfType<ConditionalExpressionSyntax>().Any(inner => inner.Ancestors().TakeWhile(a => a != q).All(a => a is not AnonymousFunctionExpressionSyntax and not InvocationExpressionSyntax)))
            c.Add("nested-ternary", Nit, q, "A conditional inside a conditional",
                "One `?:` reads as a sentence; two or more make the reader rebuild the decision tree in their head, and a later edit easily attaches to the wrong branch. A `switch` expression lists the cases one per line; `if` / `else if` works too.",
                "var result = value switch\n{\n    < 0 => \"negative\",\n    0 => \"zero\",\n    _ => \"positive\",\n};");
    }

    static void ForLoop(Cs c, ForStatementSyntax f)
    {
        // for (int i = 0; i < xs.Length; i++) { ... xs[i] ... }  where i is used for nothing else
        if (f.Declaration is not { Variables: { Count: 1 } vars } || vars[0].Initializer?.Value.ToString() != "0") return;
        var index = vars[0].Identifier.ValueText;
        if (f.Condition is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LessThanExpression } cond || cond.Left.ToString() != index) return;
        if (cond.Right is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Length" or "Count" } bound) return;
        if (f.Incrementors.Count != 1) return;
        var inc = f.Incrementors[0].ToString().Replace(" ", "");
        if (inc != index + "++" && inc != "++" + index && inc != index + "+=1") return;
        var collection = Flat(bound.Expression);
        var uses = f.Statement.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.ValueText == index).ToList();
        if (uses.Count == 0) return;
        foreach (var use in uses)
        {
            if (use.Parent is not ArgumentSyntax { Parent: BracketedArgumentListSyntax { Arguments.Count: 1, Parent: ElementAccessExpressionSyntax ea } } || Flat(ea.Expression) != collection) return;
            if ((ea.Parent is AssignmentExpressionSyntax asg && asg.Left == ea) || ea.Parent is PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax || ea.Parent is ArgumentSyntax { RefKindKeyword.RawKind: not 0 }) return;
        }
        // The collection itself must not change inside the loop (foreach would throw).
        if (f.Statement.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(m => Flat(m.Expression) == collection && m.Name.Identifier.ValueText is "Add" or "Remove" or "RemoveAt" or "Insert" or "Clear" or "RemoveAll" or "Sort" or "Reverse")) return;
        var item = collection.EndsWith('s') && collection.Length > 2 && collection.All(char.IsLetterOrDigit) ? collection[..^1] : "item";
        c.Add("for-foreach", Nit, TextSpan.FromBounds(f.SpanStart, f.CloseParenToken.Span.End), $"`{index}` is only used to read `{collection.Replace(" ", "")}[{index}]`",
            "The index is bookkeeping: start value, bound and step are three places to make an off-by-one error, and none of them is the point of the loop. `foreach` hands you each element and cannot go out of range.",
            $"foreach (var {item} in {collection.Replace(" ", "")})", "replace");
    }

    static void ForEach(Cs c, ForEachStatementSyntax fe)
    {
        // foreach (var x in query.ToList()) where nothing in the body touches the source
        if (fe.Expression is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ToList" or "ToArray" } ma, ArgumentList.Arguments.Count: 0 } inv) return;
        if (!IsLinq(c.SymbolOf(inv)) || c.TypeOf(ma.Expression) is not { } source || source.Name == "IQueryable" || source.AllInterfaces.Any(i => i.Name is "IQueryable" or "IAsyncEnumerable")) return;
        var rootName = ma.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().FirstOrDefault()?.Identifier.ValueText;
        if (rootName is null) return;
        // The copy is needed when the loop changes what it is looping over; any mention of the source in the body is enough to stay quiet.
        if (fe.Statement.DescendantTokens().Any(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == rootName)) return;
        if (fe.Statement.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.ValueText is "Remove" or "RemoveAt" or "Add" or "Clear" or "SaveChanges" or "SaveChangesAsync")) return;
        c.Add("redundant-tolist", Nit, inv, $"`{ma.Name}()` copies everything only to loop over it once",
            $"`foreach` can walk the sequence directly. `{ma.Name}()` first allocates a whole new collection with every element, which is wasted memory and time when the loop does not modify the source. (Keep the copy when the loop changes the collection it reads from.)",
            ma.Expression.ToString(), "replace");
    }

    static void Lock(Cs c, LockStatementSyntax l)
    {
        var target = Bare(l.Expression);
        if (target is not (ThisExpressionSyntax or TypeOfExpressionSyntax) && !target.IsKind(SyntaxKind.StringLiteralExpression)) return;
        c.Add("lock-target", ShouldFix, TextSpan.FromBounds(l.SpanStart, l.CloseParenToken.Span.End), $"`lock ({target})` locks on something other code can lock too",
            "`this`, a `Type` object and string literals are all reachable from outside the class (string literals are even shared across the whole process). Unrelated code that locks the same object will block yours, or deadlock with it, and nothing in this file shows why. Lock on a private object that only this class can see.",
            "private readonly Lock _gate = new();   // System.Threading.Lock (.NET 9+); before that: private readonly object _gate = new();\n…\nlock (_gate)");
    }

    // ---------------------------------------------------------------- structure

    /// <summary>The bodies nesting is measured in: each method, local function, accessor, and the top-level statements as one.</summary>
    static IEnumerable<(SyntaxNode Owner, IEnumerable<StatementSyntax> Statements)> Units(Cs c, CompilationUnitSyntax root)
    {
        var top = root.Members.OfType<GlobalStatementSyntax>().Where(c.In).Select(g => g.Statement).ToList();
        if (top.Count > 0) yield return (root, top);
        foreach (var node in root.DescendantNodes().Where(c.In))
        {
            var body = node switch
            {
                BaseMethodDeclarationSyntax m => m.Body,
                LocalFunctionStatementSyntax f => f.Body,
                AccessorDeclarationSyntax a => a.Body,
                _ => null,
            };
            if (body is not null) yield return (node, body.Statements);
        }
    }

    static void Nesting(Cs c, (SyntaxNode Owner, IEnumerable<StatementSyntax> Statements) unit)
    {
        (int Depth, SyntaxNode? At) deepest = (0, null);
        void Walk(SyntaxNode node, int depth)
        {
            foreach (var child in node.ChildNodes())
            {
                if (child is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax) continue;
                var nests = child is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax
                    || (child is IfStatementSyntax && child.Parent is not ElseClauseSyntax);
                var d = nests ? depth + 1 : depth;
                if (nests && d > deepest.Depth) deepest = (d, child);
                Walk(child, d);
            }
        }
        foreach (var s in unit.Statements)
        {
            var nests = s is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax or IfStatementSyntax;
            if (nests && deepest.Depth < 1) deepest = (1, s);
            Walk(s, nests ? 1 : 0);
        }
        if (deepest.Depth < 4 || deepest.At is null) return;
        var head = deepest.At switch
        {
            IfStatementSyntax i => TextSpan.FromBounds(i.SpanStart, i.CloseParenToken.Span.End),
            ForStatementSyntax f => TextSpan.FromBounds(f.SpanStart, f.CloseParenToken.Span.End),
            ForEachStatementSyntax f => TextSpan.FromBounds(f.SpanStart, f.CloseParenToken.Span.End),
            WhileStatementSyntax w => TextSpan.FromBounds(w.SpanStart, w.CloseParenToken.Span.End),
            SwitchStatementSyntax s => TextSpan.FromBounds(s.SpanStart, s.CloseParenToken.Span.End),
            var n => new TextSpan(n.SpanStart, Math.Min(n.Span.Length, 40)),
        };
        c.Add("deep-nesting", ShouldFix, head, $"Control flow nested {deepest.Depth} levels deep",
            "To understand this line a reader has to hold every enclosing condition in their head at once. Deep nesting is where missed cases hide, and it makes diffs hard to review. Flatten it: handle the unusual cases first and leave early (guard clauses), use `continue` to skip in loops, and extract the inner block into a method whose name says what it does.",
            "if (!valid) return;          // guard clause: the special case leaves early\nforeach (var item in items)\n{\n    if (!item.IsActive) continue;\n    Process(item);            // the main path stays at one level\n}");
    }

    /// <summary>Three or more consecutive statements that appear twice, token for token.</summary>
    static void Duplicates(Cs c, CompilationUnitSyntax root)
    {
        const int Window = 3;
        var lists = new List<List<StatementSyntax>>();
        var top = root.Members.OfType<GlobalStatementSyntax>().Where(c.In).Select(g => g.Statement).ToList();
        if (top.Count >= Window) lists.Add(top);
        foreach (var node in root.DescendantNodes().Where(c.In))
        {
            if (node is BlockSyntax b && b.Statements.Count >= Window) lists.Add([.. b.Statements]);
            else if (node is SwitchSectionSyntax s && s.Statements.Count >= Window) lists.Add([.. s.Statements]);
        }
        var seen = new Dictionary<string, (int List, int Index)>();
        var flat = lists.Select(l => l.Select(Flat).ToList()).ToList();
        var reported = new HashSet<StatementSyntax>();
        var count = 0;
        for (var li = 0; li < lists.Count && count < 2; li++)
        {
            for (var i = 0; i + Window <= lists[li].Count && count < 2; i++)
            {
                if (reported.Contains(lists[li][i])) continue;
                var key = string.Join("\u0001", flat[li].Skip(i).Take(Window));
                // Too little code to be worth a method (three one-word calls), or declarations only.
                if (key.Count(ch => ch == ' ') < 24) continue;
                if (!seen.TryGetValue(key, out var first)) { seen[key] = (li, i); continue; }
                if (first.List == li && i - first.Index < Window) continue;
                // A block and the block that contains it are the same code, not a copy.
                if (lists[first.List][first.Index].Span.Contains(lists[li][i].Span) || lists[li][i].Span.Contains(lists[first.List][first.Index].Span)) continue;
                var length = Window;
                while (i + length < lists[li].Count && first.Index + length < lists[first.List].Count
                    && !(first.List == li && first.Index + length >= i) && flat[li][i + length] == flat[first.List][first.Index + length]) length++;
                var here = lists[li].Skip(i).Take(length).ToList();
                var there = lists[first.List].Skip(first.Index).Take(length).ToList();
                foreach (var s in here) reported.Add(s);
                var (a1, a2) = (c.Line(there[0].SpanStart), c.Line(there[^1].Span.End - 1));
                c.Add("duplicate-code", ShouldFix, TextSpan.FromBounds(here[0].SpanStart, here[^1].Span.End), $"These {length} statements repeat lines {a1}-{a2}",
                    "Copied code has to be fixed twice, and sooner or later one copy gets the fix and the other does not. That is one of the most common sources of \"we fixed that bug already\" incidents. Put the shared steps in one method and call it from both places; what differs between the copies becomes its parameters.",
                    "void SharedStep(/* what differs between the two copies */)\n{\n    // the repeated statements, once\n}");
                count++;
            }
        }
    }

    static readonly Regex CodeLike = new(@"[;{]\s*$|^\}$|^(if|for|foreach|while|switch|return|var|await|using)\b.*[\(;]", RegexOptions.CultureInvariant);
    static readonly Regex Prose = new(@"[a-z]\.\s+[A-Za-z]|^[A-Z][a-z]+\s+[a-z]+\s+[a-z]+\s|\b(e\.g|i\.e)\b", RegexOptions.CultureInvariant);
    static readonly Regex Todo = new(@"^\s*(TODO|FIXME|HACK|XXX)\b", RegexOptions.CultureInvariant);

    static bool IsCommentedCode(string content)
    {
        content = content.Trim();
        if (content.Length < 4 || content.StartsWith('/') || !CodeLike.IsMatch(content) || Prose.IsMatch(content)) return content is "{" or "}";
        var source = content.EndsWith('{') ? content + " }" : content;
        var statement = SyntaxFactory.ParseStatement(source, options: CSharpRunner.ParseOptions);
        if (statement.ContainsDiagnostics || statement.FullSpan.Length < source.Length) return false;
        return statement switch
        {
            LabeledStatementSyntax or EmptyStatementSyntax => false,
            ExpressionStatementSyntax { Expression: InvocationExpressionSyntax or AssignmentExpressionSyntax or PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax or AwaitExpressionSyntax } => true,
            ExpressionStatementSyntax => false,
            ReturnStatementSyntax { Expression: IdentifierNameSyntax } => false,   // "return early;" is prose
            LocalFunctionStatementSyntax { Body: null, ExpressionBody: null } => false,   // "call Save();" is prose
            LocalDeclarationStatementSyntax d => d.Declaration.Variables.All(v => v.Initializer is not null) || d.Declaration.Type is PredefinedTypeSyntax,
            _ => true,
        };
    }

    static void Comments(Cs c, CompilationUnitSyntax root)
    {
        var comments = root.DescendantTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) && c.In(t.Span)).ToList();
        var codeLines = new List<(int Line, SyntaxTrivia Trivia)>();
        foreach (var t in comments)
        {
            var content = t.ToString()[2..];
            if (Todo.IsMatch(content))
            {
                if (!c.Findings.Any(f => f.Rule == "todo-comment"))
                    c.Add("todo-comment", Nit, t.Span, "A TODO is still in the finished code",
                        "A TODO in merged code is a promise nobody is tracking. Either do it now, or turn it into a ticket and put the ticket number in the comment so someone can find out whether it still matters.");
                continue;
            }
            if (content.Trim() is "{" or "}" || IsCommentedCode(content)) codeLines.Add((c.Line(t.SpanStart), t));
        }
        // Groups of neighbouring lines; a lone "{" or "}" is not code.
        for (var i = 0; i < codeLines.Count;)
        {
            var j = i;
            while (j + 1 < codeLines.Count && codeLines[j + 1].Line == codeLines[j].Line + 1) j++;
            var group = codeLines.Skip(i).Take(j - i + 1).ToList();
            var real = group.Count(g => g.Trivia.ToString()[2..].Trim() is not ("{" or "}"));
            if (real > 0)
            {
                c.Add("commented-out-code", Nit, TextSpan.FromBounds(group[0].Trivia.SpanStart, group[^1].Trivia.Span.End),
                    group.Count == 1 ? "Commented-out code" : $"{group.Count} lines of commented-out code",
                    "Nobody knows whether commented-out code still works, why it was kept, or whether it is safe to delete, so it stays for years. Version control already has the old version: delete it, and `git log -S` will find it if it is ever wanted.");
                if (c.Findings.Count(f => f.Rule == "commented-out-code") >= 2) return;
            }
            i = j + 1;
        }
    }

    static readonly HashSet<double> EverydayNumbers = [0, 1, 2, -1, 10, 100, 1000, 1024, 60, 24, 3600, 365, 0.5];

    /// <summary>A literal that means something (a rate, a limit) and appears more than once, or a bare fractional factor.</summary>
    static void MagicNumbers(Cs c, List<SyntaxNode> nodes)
    {
        var eligible = new List<(LiteralExpressionSyntax Literal, double Value, BinaryExpressionSyntax In)>();
        foreach (var lit in nodes.OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.NumericLiteralExpression)))
        {
            if (lit.Token.Value is not IConvertible raw || SafeDouble(raw) is not { } value) continue;
            SyntaxNode e = lit;
            while (e.Parent is ParenthesizedExpressionSyntax or PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.UnaryMinusExpression } or CastExpressionSyntax) e = e.Parent;
            if (e.Parent is not BinaryExpressionSyntax b) continue;
            if (b.Kind() is not (SyntaxKind.MultiplyExpression or SyntaxKind.DivideExpression or SyntaxKind.AddExpression or SyntaxKind.SubtractExpression
                or SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression
                or SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression)) continue;
            var other = Bare(b.Left == e ? b.Right : b.Left);
            if (other is LiteralExpressionSyntax || EverydayNumbers.Contains(Math.Abs(value))) continue;
            // Already named, or in a place where a literal is the convention.
            if (lit.Ancestors().Any(a => a is FieldDeclarationSyntax or EnumMemberDeclarationSyntax or AttributeSyntax or ParameterSyntax or BracketedArgumentListSyntax
                or LocalDeclarationStatementSyntax { IsConst: true } or InterpolationSyntax or RangeExpressionSyntax or PatternSyntax
                || (a is MethodDeclarationSyntax m && m.AttributeLists.Count > 0) || (a is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.ModuloExpression }))) continue;
            eligible.Add((lit, value, b));
        }
        var reported = 0;
        foreach (var g in eligible.GroupBy(x => x.Value).OrderBy(g => g.First().Literal.SpanStart))
        {
            if (reported >= 3) break;
            var first = g.First();
            var fractional = first.Value != Math.Floor(first.Value) && first.In.Kind() is SyntaxKind.MultiplyExpression or SyntaxKind.DivideExpression;
            var times = g.Select(x => c.Line(x.Literal.SpanStart)).Distinct().Count();
            if (times < 2 && !fractional) continue;
            var text = first.Literal.Token.Text;
            var type = first.Literal.Token.Value switch { decimal => "decimal", double => "double", float => "float", long => "long", _ => "int" };
            c.Add("magic-number", Nit, first.In, times >= 2 ? $"`{text}` appears on {times} lines with no name" : $"What is `{text}`?",
                (times >= 2
                    ? $"The same value on {times} lines means a change (a new tax rate, a new limit) has to find every copy, and a missed one is a bug that no compiler catches. "
                    : "A bare factor tells the reader the arithmetic but not the meaning: is it a tax rate, a discount, a unit conversion? ")
                + "A named constant states the meaning once, shows up in search, and changes in one place.",
                $"const {type} NameOfWhatItMeans = {text};   // e.g. VatRate, MaxRetries, PassMark");
            reported++;
        }
    }

    // ---------------------------------------------------------------- what is good

    static void Praise(Cs c, CompilationUnitSyntax root, List<SyntaxNode> nodes, List<Diagnostic> diagnostics, List<string> good)
    {
        bool Has(string rule) => c.Findings.Any(f => f.Rule == rule);
        var methods = nodes.Where(n => n is MethodDeclarationSyntax or LocalFunctionStatementSyntax).ToList();

        var guards = methods.Count(m => (m switch { MethodDeclarationSyntax x => x.Body, LocalFunctionStatementSyntax x => x.Body, _ => null })?.Statements.FirstOrDefault()
            is IfStatementSyntax { Else: null } i && i.Statement.DescendantNodesAndSelf().Any(s => s is ReturnStatementSyntax or ThrowStatementSyntax)
            || m.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i2 => i2.Identifier.ValueText.StartsWith("ThrowIf", StringComparison.Ordinal)));
        if (guards > 0 && !Has("deep-nesting")) good.Add("Guard clauses deal with the special cases first, so the main path stays flat and easy to follow.");

        if ((nodes.OfType<UsingStatementSyntax>().Any() || nodes.OfType<LocalDeclarationStatementSyntax>().Any(l => !l.UsingKeyword.IsKind(SyntaxKind.None))) && !Has("missing-dispose"))
            good.Add("Disposable resources are in `using`, so they are released on every path, exceptions included.");

        if (nodes.OfType<AwaitExpressionSyntax>().Any() && !Has("blocking-async") && !Has("async-void") && !Has("unawaited-call"))
            good.Add("Async all the way: every asynchronous call is awaited, nothing blocks a thread.");

        if (nodes.OfType<IdentifierNameSyntax>().Any(i => i.Identifier.ValueText == "TryParse"))
            good.Add("Input is read with `TryParse`, so bad input is a handled case instead of a crash.");

        var linq = nodes.OfType<InvocationExpressionSyntax>().Where(i => i.Expression is MemberAccessExpressionSyntax && IsLinq(c.SymbolOf(i)))
            .Select(i => ((MemberAccessExpressionSyntax)i.Expression).Name.Identifier.ValueText).Distinct().ToList();
        if (linq.Count >= 2 && !Has("multiple-enumeration") && !Has("count-any"))
            good.Add($"LINQ (`{string.Join("`, `", linq.Take(3))}`) says what is wanted instead of spelling out loops and counters.");

        var thrown = nodes.OfType<ObjectCreationExpressionSyntax>().Where(o => o.Parent is ThrowStatementSyntax or ThrowExpressionSyntax).Select(o => o.Type.ToString())
            .Where(t => t.EndsWith("Exception", StringComparison.Ordinal) && t is not ("Exception" or "System.Exception")).Distinct().ToList();
        if (thrown.Count > 0) good.Add($"Failures are specific (`{string.Join("`, `", thrown.Take(2))}`): a caller can catch exactly this and nothing else.");

        if (nodes.OfType<ObjectCreationExpressionSyntax>().Any(o => o.Type.ToString().EndsWith("StringBuilder", StringComparison.Ordinal)) && !Has("string-concat-loop"))
            good.Add("Text is built with `StringBuilder` instead of repeated string concatenation.");

        if (nodes.Any(n => n is SwitchExpressionSyntax or IsPatternExpressionSyntax { Pattern: not (ConstantPatternSyntax or UnaryPatternSyntax { Pattern: ConstantPatternSyntax }) }))
            good.Add("Pattern matching keeps the branching compact and lets the compiler check the cases.");

        if (nodes.Any(n => n is FieldDeclarationSyntax f && f.Modifiers.Any(SyntaxKind.ConstKeyword) || n is LocalDeclarationStatementSyntax { IsConst: true }) && !Has("magic-number"))
            good.Add("Values with a meaning are named constants, not numbers scattered through the code.");

        var locals = nodes.OfType<VariableDeclaratorSyntax>().Select(v => v.Identifier.ValueText).Where(n => n.Length > 0).Distinct().ToList();
        if (locals.Count >= 3 && locals.Average(n => n.Length) >= 5 && !Has("unclear-name") && !Has("naming-convention"))
            good.Add($"Names say what things hold (`{string.Join("`, `", locals.OrderByDescending(n => n.Length).Take(2).Reverse())}`), so the code needs few comments.");

        var bodies = methods.Select(m => m.DescendantTokens().Select(t => c.Tree.GetLineSpan(t.Span).StartLinePosition.Line).Distinct().Count()).ToList();
        if (bodies.Count >= 2 && bodies.Max() <= 15 && !Has("duplicate-code"))
            good.Add($"Small methods with one job each (the longest is {bodies.Max()} lines): easy to name, test and reuse.");

        if (c.Clean && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Warning) && c.Findings.Count == 0 && good.Count < 2)
            good.Add("Compiles without a single warning, nullable checks included.");
    }
}
