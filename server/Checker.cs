using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CodeDojo;

public record TestResult(string Name, bool Pass, string Detail);
public record CheckResult(bool Passed, bool Compiled, List<Diag> Diagnostics, List<TestResult> Tests,
    string Stdout, string Stderr, bool TimedOut, long Ms)
{
    /// <summary>What an OpenTelemetry web step captured (spans and logs, CSharpRunner.Otel.cs), for the waterfall on the page.</summary>
    public JsonNode? Telemetry { get; init; }
    /// <summary>What an Anthropic step sent to the fake API and got back (CSharpRunner.Ai.cs), for the request inspector on the page.</summary>
    public JsonNode? Ai { get; init; }
}

/// <summary>
/// Grades a "code" step. A step can combine three kinds of check:
///   require / forbid   regexes the source must (not) match, e.g. "use a foreach loop"
///   tests              run the program with stdin, compare what it prints
///   template           hidden harness around the learner's code that calls Dojo.Check / Dojo.Eq
/// </summary>
public sealed class Checker(CSharpRunner runner)
{
    /// <param name="extra">Earlier pieces this step "uses", compiled alongside (Pacing.cs).</param>
    /// <param name="wrapped">The learner's code already wrapped into its own file (a "uses" step, Pacing.cs): the template is
    /// then compiled on its own as the harness, and the code is compiled from this file instead of at {{CODE}}.</param>
    public async Task<CheckResult> Check(JsonObject step, string code, IReadOnlyList<(string Path, string Text)>? extra = null, (string Path, string Text)? wrapped = null)
    {
        var results = new List<TestResult>();
        var bare = StripCommentsAndStrings(code);

        foreach (var rule in Rules(step, "require"))
            results.Add(new(rule.Message, Regex.IsMatch(bare, rule.Pattern, RegexOptions.Singleline), "Your code needs this to count as solved."));
        foreach (var rule in Rules(step, "forbid"))
            results.Add(new(rule.Message, !Regex.IsMatch(bare, rule.Pattern, RegexOptions.Singleline), "This exercise asks you to solve it another way."));

        // "interleavings": graded by running the code under every interleaving (Interleave.cs).
        if (step["interleavings"] is { } interleavings) return await Interleave.Grade(runner, interleavings, code, results);

        var (web, efCore) = CSharpRunner.Frameworks((string?)step["framework"]);
        var xunit = CSharpRunner.HasXunit((string?)step["framework"]) || step["xunit"] is JsonObject;
        var files = wrapped is { } w ? [.. extra ?? [], w] : extra;
        // The learner writes the tests: they run against the real code and against planted bugs (XunitCheck.cs).
        if (step["xunit"] is JsonObject spec && spec["target"] is not null)
            return await XunitCheck.LearnerTests(runner, spec, code, results, files, web, efCore, CSharpRunner.HasAnthropic((string?)step["framework"]));
        var otel = CSharpRunner.HasOtel((string?)step["framework"]);
        var anthropic = CSharpRunner.HasAnthropic((string?)step["framework"]);
        // gRPC steps: the step's .proto is compiled by the real protoc first (CSharpRunner.Rpc.cs).
        var (protoFiles, protoErrors) = CSharpRunner.GenerateProto(step["proto"]);
        if (protoErrors.Count > 0) return new(false, false, protoErrors, results, "", "", false, 0);
        if (protoFiles.Count > 0) files = [.. files ?? [], .. protoFiles];
        var (program, diags) = runner.Compile(wrapped is null ? code : "", (string?)step["template"], web, efCore: efCore, extra: files, xunit: xunit, otel: otel, anthropic: anthropic, rpc: (string?)step["framework"]);
        if (program is null)
            return new(false, false, diags, results, "", "", false, 0);

        using (program)
        {
            var tests = step["tests"] as JsonArray ?? [];
            string stdout = "", stderr = "";
            var timedOut = false;
            long ms = 0;

            if (tests.Count == 0)
            {
                var run = await runner.Run(program, (string?)step["stdin"]);
                (stdout, stderr, timedOut, ms) = (run.Stdout, run.Stderr, run.TimedOut, run.Ms);
                results.AddRange(run.Marks.Select(m => new TestResult(m.Name, m.Pass, m.Detail)));
                if (run.TimedOut) results.Add(new("Finishes in time", false, "Your program ran for too long and was stopped. Is there a loop that never ends, or is it waiting for something that never happens?"));
                else if (run.ExitCode != 0) results.Add(new("Runs without crashing", false, FirstLine(run.Stderr)));
                else if (run.Marks.Count == 0 && web && !program.Xunit) results.Add(new("The server starts", false, "Your program ended before the tests could call it. Does it end with app.Run()?"));
                else if (run.Marks.Count == 0 && program.Xunit && CSharpRunner.ReadXunit(program) is not null) results.Add(new("xUnit finds the tests", false, XunitCheck.NoTests));
                else if (run.Marks.Count == 0) results.Add(new("Runs without crashing", true, ""));
                // Test-driven steps: the learner writes the code and their own tests, the hidden tests check the code.
                if (program.Xunit && step["xunit"] is JsonObject own && CSharpRunner.ReadXunit(program) is { } cases)
                    results.AddRange(XunitCheck.OwnTests(own, (string?)step["template"], cases));
            }
            else
            {
                var n = 0;
                foreach (var t in tests.OfType<JsonObject>())
                {
                    n++;
                    var name = (string?)t["name"] ?? (tests.Count == 1 ? "Prints the expected output" : $"Test {n}");
                    var run = await runner.Run(program, (string?)t["stdin"]);
                    ms += run.Ms;
                    if (n == 1)
                    {
                        (stdout, stderr) = (run.Stdout, run.Stderr);
                        results.AddRange(run.Marks.Select(m => new TestResult(m.Name, m.Pass, m.Detail)));
                    }
                    if (run.TimedOut) { timedOut = true; results.Add(new(name, false, "Ran for too long and was stopped. Is there a loop that never ends, or is it waiting for something that never happens?")); continue; }
                    if (run.ExitCode != 0) { results.Add(new(name, false, "Crashed: " + FirstLine(run.Stderr))); continue; }

                    var actual = Tidy(run.Stdout);
                    var input = (string?)t["stdin"] is { Length: > 0 } s ? $"With input {Quote(s)}: " : "";
                    if ((string?)t["expect"] is { } expect)
                    {
                        var ok = actual == Tidy(expect);
                        results.Add(new(name, ok, ok ? "" : $"{input}expected\n{Tidy(expect)}\nbut your program printed\n{(actual.Length == 0 ? "(nothing)" : actual)}"));
                    }
                    else if ((string?)t["expectContains"] is { } part)
                    {
                        var ok = actual.Contains(Tidy(part), StringComparison.Ordinal);
                        results.Add(new(name, ok, ok ? "" : $"{input}the output should contain\n{Tidy(part)}\nbut your program printed\n{(actual.Length == 0 ? "(nothing)" : actual)}"));
                    }
                }
            }
            return new(results.Count > 0 && results.All(r => r.Pass), true, diags, results, stdout, stderr, timedOut, ms) { Telemetry = program.Otel ? ReadTelemetry(program) : null, Ai = program.Anthropic ? ReadDump(program, CSharpRunner.AiDumpFile) : null };
        }
    }

    static IEnumerable<(string Pattern, string Message)> Rules(JsonObject step, string key) =>
        (step[key] as JsonArray ?? []).OfType<JsonObject>()
            .Select(r => ((string?)r["pattern"] ?? "", (string?)r["message"] ?? key));

    static JsonNode? ReadTelemetry(Compiled program) => ReadDump(program, CSharpRunner.OtelDumpFile);

    static JsonNode? ReadDump(Compiled program, string file)
    {
        var path = Path.Combine(program.Dir, file);
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    static string FirstLine(string s) => s.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "The program exited with an error.";

    static string Quote(string s) => "\"" + s.TrimEnd('\n').Replace("\n", "\\n") + "\"";

    /// <summary>Compare output the way a person would: ignore trailing spaces and blank lines at the end.</summary>
    public static string Tidy(string s) =>
        string.Join("\n", s.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd())).Trim('\n');

    /// <summary>So that `// use foreach` in a comment cannot satisfy a "must use foreach" rule.</summary>
    /// Uses the real C# lexer, so nested quotes, raw strings and interpolation are handled correctly:
    /// literal text is blanked, comments are dropped, and code inside the { } of an interpolated
    /// string stays, because it is real code.
    public static string StripCommentsAndStrings(string code)
    {
        var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(code).GetRoot();
        var sb = new System.Text.StringBuilder(code.Length);

        void Trivia(Microsoft.CodeAnalysis.SyntaxTriviaList list)
        {
            foreach (var t in list)
            {
                var kind = Microsoft.CodeAnalysis.CSharp.CSharpExtensions.Kind(t);
                var isComment = kind is Microsoft.CodeAnalysis.CSharp.SyntaxKind.SingleLineCommentTrivia
                    or Microsoft.CodeAnalysis.CSharp.SyntaxKind.MultiLineCommentTrivia
                    or Microsoft.CodeAnalysis.CSharp.SyntaxKind.SingleLineDocumentationCommentTrivia
                    or Microsoft.CodeAnalysis.CSharp.SyntaxKind.MultiLineDocumentationCommentTrivia;
                sb.Append(isComment ? " " : t.ToFullString());
            }
        }

        foreach (var token in root.DescendantTokens())
        {
            Trivia(token.LeadingTrivia);
            var kind = Microsoft.CodeAnalysis.CSharp.CSharpExtensions.Kind(token);
            sb.Append(kind switch
            {
                Microsoft.CodeAnalysis.CSharp.SyntaxKind.StringLiteralToken
                    or Microsoft.CodeAnalysis.CSharp.SyntaxKind.Utf8StringLiteralToken
                    or Microsoft.CodeAnalysis.CSharp.SyntaxKind.SingleLineRawStringLiteralToken
                    or Microsoft.CodeAnalysis.CSharp.SyntaxKind.MultiLineRawStringLiteralToken => "\"\"",
                Microsoft.CodeAnalysis.CSharp.SyntaxKind.CharacterLiteralToken => "' '",
                Microsoft.CodeAnalysis.CSharp.SyntaxKind.InterpolatedStringTextToken => "",
                _ => token.Text,
            });
            Trivia(token.TrailingTrivia);
        }
        return sb.ToString();
    }
}
