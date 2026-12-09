using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeDojo;

/// <summary>
/// "Compare with the reference solution": the learner's passing code beside the step's reference solution as a
/// line diff, with two or three differences worked out from both programs (different building blocks, size, nesting,
/// what the reviewer says about each). The reference is one good answer, not the only one, and the text says so.
/// </summary>
public static partial class CodeReview
{
    /// <param name="Kind">"same", "changed" (both sides differ), "removed" (only in yours) or "added" (only in the reference).</param>
    public sealed record DiffRow(string Kind, int? Left, string? LeftText, int? Right, string? RightText);

    public sealed record Comparison(string Language, bool Same, List<DiffRow> Rows, List<string> Differences, string Note);

    /// <summary>What a program is made of, for telling two solutions apart.</summary>
    public sealed record Profile(int Lines, int Nesting, int Functions, SortedSet<string> Uses);

    const int MaxDiffLines = 600;

    static string[] TidyLines(string code)
    {
        var lines = code.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return [.. lines.Take(MaxDiffLines)];
    }

    public static Comparison Compare(CSharpRunner? runner, string language, string code, string reference, Input? input = null)
    {
        language = Normal(language);
        var yours = TidyLines(code);
        var theirs = TidyLines(reference);
        var rows = Diff(yours, theirs);
        var same = rows.All(r => r.Kind == "same");
        var differences = new List<string>();
        if (same)
            differences.Add("Your solution is the reference solution, line for line (layout aside).");
        else
        {
            var mine = ProfileOf(language, string.Join("\n", yours));
            var ref_ = ProfileOf(language, string.Join("\n", theirs));

            // 1. Different building blocks.
            var onlyRef = ref_.Uses.Except(mine.Uses).Take(4).ToList();
            var onlyMine = mine.Uses.Except(ref_.Uses).Take(4).ToList();
            static string List(List<string> names) => string.Join(", ", names.Select(n => $"`{n}`"));
            if (onlyRef.Count > 0 && onlyMine.Count > 0) differences.Add($"Different building blocks: the reference uses {List(onlyRef)}; yours uses {List(onlyMine)}.");
            else if (onlyRef.Count > 0) differences.Add($"The reference also uses {List(onlyRef)}, which your version does without.");
            else if (onlyMine.Count > 0) differences.Add($"Yours uses {List(onlyMine)}, which the reference does without.");

            // 2. What the reviewer says about each.
            if (Handles(language))
            {
                var yourReview = Run(runner, (input ?? new Input(language, code)) with { Code = code, Passed = false });
                var refReview = Run(runner, (input ?? new Input(language, reference)) with { Code = reference, Starter = null, Passed = false });
                int Serious(Review r) => r.Findings.Count(f => f.Severity != Nit);
                if (Serious(yourReview) != Serious(refReview) || yourReview.Findings.Count != refReview.Findings.Count)
                    differences.Add($"The reviewer has {Plural(yourReview.Findings.Count, "comment")} on yours ({Serious(yourReview)} beyond nits) and {Plural(refReview.Findings.Count, "comment")} on the reference.");
            }

            // 3. Size, nesting, structure.
            if (Math.Abs(mine.Lines - ref_.Lines) >= Math.Max(3, Math.Min(mine.Lines, ref_.Lines) * 3 / 10))
                differences.Add(mine.Lines > ref_.Lines
                    ? $"Yours is {mine.Lines} lines of code, the reference {ref_.Lines}. Shorter is not better by itself: look at which steps the reference does not need."
                    : $"Yours is {mine.Lines} lines of code, the reference {ref_.Lines}: you got there with less.");
            if (mine.Nesting != ref_.Nesting && Math.Max(mine.Nesting, ref_.Nesting) >= 3)
                differences.Add($"Deepest nesting: {mine.Nesting} levels in yours, {ref_.Nesting} in the reference. Flatter code is easier to review.");
            if (mine.Functions != ref_.Functions && differences.Count < 3)
                differences.Add($"You split the work into {Plural(mine.Functions, FunctionWord(language))}; the reference uses {ref_.Functions}.");
            if (differences.Count == 0)
                differences.Add("Same approach and the same building blocks: the differences are in naming and layout only.");
        }
        return new Comparison(language, same, rows, differences.Take(3).ToList(),
            "The reference is one good answer, not the only one. A difference is something to look at, not a mistake.");
    }

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{(n == 0 ? "no" : n.ToString())} {word}{(word.EndsWith("y", StringComparison.Ordinal) ? "" : "s")}".Replace("querys", "queries");
    static string FunctionWord(string language) => language switch { "csharp" => "method", "sql" => "statement", _ => "function" };

    /// <summary>A line diff (longest common subsequence, leading and trailing whitespace ignored), with neighbouring removals and additions paired as "changed".</summary>
    public static List<DiffRow> Diff(string[] left, string[] right)
    {
        int n = left.Length, m = right.Length;
        var a = left.Select(l => l.Trim()).ToArray();
        var b = right.Select(l => l.Trim()).ToArray();
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var rows = new List<DiffRow>();
        var removed = new List<int>();
        var added = new List<int>();
        void Flush()
        {
            var pairs = Math.Min(removed.Count, added.Count);
            for (var k = 0; k < pairs; k++) rows.Add(new("changed", removed[k] + 1, left[removed[k]], added[k] + 1, right[added[k]]));
            for (var k = pairs; k < removed.Count; k++) rows.Add(new("removed", removed[k] + 1, left[removed[k]], null, null));
            for (var k = pairs; k < added.Count; k++) rows.Add(new("added", null, null, added[k] + 1, right[added[k]]));
            removed.Clear();
            added.Clear();
        }
        int x = 0, y = 0;
        while (x < n || y < m)
        {
            if (x < n && y < m && a[x] == b[y]) { Flush(); rows.Add(new("same", x + 1, left[x], y + 1, right[y])); x++; y++; }
            else if (y < m && (x == n || lcs[x, y + 1] >= lcs[x + 1, y])) added.Add(y++);
            else removed.Add(x++);
        }
        Flush();
        return rows;
    }

    static readonly HashSet<string> EverydayCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "WriteLine", "Write", "ReadLine", "ToString", "Parse", "print", "log", "input", "int", "str", "float", "len", "Main", "main", "nameof", "String", "Number",
    };

    static readonly Regex CallName = Rx(@"(?<![\w$.])([A-Za-z_$][\w$]*)\s*\(|\.([A-Za-z_$][\w$]*)\s*\(");
    static readonly HashSet<string> NotCalls = ["if", "for", "while", "switch", "return", "function", "def", "class", "catch", "elif", "and", "or", "not", "in", "is", "with", "except",
        "lambda", "await", "async", "typeof", "new", "throw", "else", "print", "constructor", "super", "yield", "assert", "raise", "del", "from", "import", "as", "of", "do", "try"];

    /// <summary>Lines of code, deepest nesting, number of functions and the names of what the code is built from.</summary>
    public static Profile ProfileOf(string language, string code)
    {
        var uses = new SortedSet<string>(StringComparer.Ordinal);
        if (language == "csharp")
        {
            var root = CSharpSyntaxTree.ParseText(code, CSharpRunner.ParseOptions).GetCompilationUnitRoot();
            var nodes = root.DescendantNodes().ToList();
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case InvocationExpressionSyntax inv:
                        var name = inv.Expression switch { MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText, IdentifierNameSyntax id => id.Identifier.ValueText, GenericNameSyntax g => g.Identifier.ValueText, _ => null };
                        if (name is not null && !EverydayCalls.Contains(name)) uses.Add(name);
                        break;
                    case ObjectCreationExpressionSyntax o when o.Type.ToString() is var t && !t.EndsWith("Exception", StringComparison.Ordinal): uses.Add("new " + t); break;
                    case ForStatementSyntax: uses.Add("for loop"); break;
                    case ForEachStatementSyntax: uses.Add("foreach loop"); break;
                    case WhileStatementSyntax or DoStatementSyntax: uses.Add("while loop"); break;
                    case SwitchExpressionSyntax: uses.Add("switch expression"); break;
                    case SwitchStatementSyntax: uses.Add("switch statement"); break;
                    case ConditionalExpressionSyntax: uses.Add("?: operator"); break;
                    case IsPatternExpressionSyntax { Pattern: not ConstantPatternSyntax }: uses.Add("pattern matching"); break;
                    case TryStatementSyntax: uses.Add("try/catch"); break;
                    case QueryExpressionSyntax: uses.Add("LINQ query syntax"); break;
                    case InterpolatedStringExpressionSyntax: uses.Add("string interpolation"); break;
                    case AnonymousFunctionExpressionSyntax: uses.Add("lambda"); break;
                    case RecordDeclarationSyntax: uses.Add("record"); break;
                }
            }
            var nesting = 0;
            foreach (var node in nodes.Where(IsNestingNode))
                nesting = Math.Max(nesting, 1 + node.Ancestors().Count(IsNestingNode));
            var lines = root.DescendantTokens().Select(t => t.GetLocation().GetLineSpan().StartLinePosition.Line).Distinct().Count();
            return new Profile(lines, nesting, nodes.Count(x => x is MethodDeclarationSyntax or LocalFunctionStatementSyntax), uses);
        }

        var masked = Mask(code, language, []);
        var codeLines = masked.Split('\n').Count(l => l.Trim().Length > 0);
        if (language == "sql")
        {
            foreach (var (label, pattern) in new[]
            {
                ("LEFT JOIN", @"\bLEFT\s+(OUTER\s+)?JOIN\b"), ("JOIN", @"(?<!LEFT\s|RIGHT\s|FULL\s|OUTER\s|CROSS\s)\bJOIN\b"), ("CROSS JOIN", @"\bCROSS\s+JOIN\b"),
                ("GROUP BY", @"\bGROUP\s+BY\b"), ("HAVING", @"\bHAVING\b"), ("subquery", @"\(\s*SELECT\b"), ("CTE (WITH)", @"(^|;)\s*WITH\b"),
                ("window function (OVER)", @"\bOVER\s*\("), ("DISTINCT", @"\bDISTINCT\b"), ("UNION", @"\bUNION\b"), ("CASE", @"\bCASE\b"), ("EXISTS", @"\bEXISTS\b"),
                ("IN (...)", @"\bIN\s*\("), ("ORDER BY", @"\bORDER\s+BY\b"), ("LIMIT", @"\bLIMIT\b"), ("COALESCE", @"\b(COALESCE|IFNULL)\s*\("),
                ("COUNT", @"\bCOUNT\s*\("), ("SUM", @"\bSUM\s*\("), ("AVG", @"\bAVG\s*\("), ("MAX / MIN", @"\b(MAX|MIN)\s*\("), ("LIKE", @"\bLIKE\b"),
            })
                if (Regex.IsMatch(masked, pattern, RegexOptions.IgnoreCase)) uses.Add(label);
            var depth = 0;
            var deepest = 0;
            foreach (var ch in masked) { if (ch == '(') deepest = Math.Max(deepest, ++depth); else if (ch == ')') depth = Math.Max(0, depth - 1); }
            return new Profile(codeLines, deepest, masked.Split(';').Count(s => s.Trim().Length > 0), uses);
        }

        foreach (Match m in CallName.Matches(masked))
        {
            var name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            if (!NotCalls.Contains(name) && !EverydayCalls.Contains(name)) uses.Add(name);
        }
        var python = language == "python";
        foreach (var (label, pattern) in python
            ? new[] { ("for loop", @"^\s*for\b"), ("while loop", @"^\s*while\b"), ("comprehension", @"[\[{(][^\[\]{}()\n]*\bfor\s+\w+(\s*,\s*\w+)*\s+in\b"), ("lambda", @"\blambda\b"), ("try/except", @"^\s*try\s*:"), ("with", @"^\s*with\b"), ("f-string", @"\b[fF][""']"), ("class", @"^\s*class\b") }
            : new[] { ("for loop", @"\bfor\s*\("), ("while loop", @"\bwhile\s*\("), ("arrow function", @"=>"), ("?: operator", @"\?[^.?:\n]+:"), ("try/catch", @"\btry\s*\{"), ("template literal", @"`"), ("spread (...)", @"\.\.\."), ("async/await", @"\bawait\b"), ("class", @"\bclass\s+\w") })
            if (Regex.IsMatch(masked, pattern, RegexOptions.Multiline)) uses.Add(label);
        int nest;
        if (python)
        {
            var indents = masked.Split('\n').Where(l => l.Trim().Length > 0).Select(Indent).Distinct().Order().ToList();
            nest = Math.Max(0, indents.Count - 1);
        }
        else
        {
            var depth = 0;
            nest = 0;
            foreach (var ch in masked) { if (ch == '{') nest = Math.Max(nest, ++depth); else if (ch == '}') depth = Math.Max(0, depth - 1); }
        }
        var functions = Regex.Matches(masked, python ? @"^\s*(async\s+)?def\s" : @"\bfunction\b|=>", RegexOptions.Multiline).Count;
        return new Profile(codeLines, nest, functions, uses);
    }

    static bool IsNestingNode(SyntaxNode n) => n is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax
        || (n is IfStatementSyntax && n.Parent is not ElseClauseSyntax);
}
