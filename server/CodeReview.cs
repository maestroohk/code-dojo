using System.Text.Json;
using System.Text.Json.Nodes;

namespace CodeDojo;

/// <summary>
/// "Review my solution": after a code step passes, a reviewer's critique of the learner's code, the way a senior
/// reviews a pull request. Passing the checks is not the same as writing good code; this closes that gap.
///
/// Two layers, like "Explain this error" (ErrorKb.cs + Tutor.cs):
///   * offline, always: real static analysis. C# through Roslyn (CodeReview.CSharp.cs: syntax + semantic model + the
///     compiler's own warnings), SQL / Python / TypeScript / JavaScript through a smaller rule set over the code with
///     its comments and strings masked out (CodeReview.Poly.cs).
///   * optional: an AI review through the tutor's Anthropic client (CodeReview.Ai.cs), only when a key is saved.
///
/// A finding is one review comment: a severity in review convention (must-fix / should-fix / nit), the line, the
/// quoted code, why it matters at work, and a concrete rewrite. A review also says what is good.
/// Where the step has a reference solution, "Compare with the reference solution" (CodeReview.Compare.cs) is a
/// side-by-side diff with a few computed differences; the server gives it out only for code that passes the checks.
///
/// Precision beats recall: a rule that is not sure stays quiet. Lines the learner did not write (unchanged starter
/// lines) are not commented on, except for must-fix findings.
/// </summary>
public static partial class CodeReview
{
    public const string MustFix = "must-fix";
    public const string ShouldFix = "should-fix";
    public const string Nit = "nit";

    /// <summary>One review comment.</summary>
    /// <param name="Rule">The rule's id (see <see cref="Rules"/>), or "ai" for a comment from the AI reviewer.</param>
    /// <param name="Snippet">The code the comment is about, quoted from the learner's own line.</param>
    /// <param name="Suggestion">The suggested code, when there is one.</param>
    /// <param name="SuggestionKind">"replace": the suggestion replaces the snippet as it stands. "example": the shape of the fix.</param>
    public sealed record Finding(string Rule, string Severity, int Line, int EndLine, string Snippet, string Title, string Why,
        string? Suggestion = null, string? SuggestionKind = null, string Source = "offline");

    /// <param name="Verdict">"changes-requested" (a must-fix), "approved-with-suggestions" (should-fix only) or "approved".</param>
/// <param name="Hidden">Smaller comments left out so the review stays readable.</param>
    /// <param name="Note">Set when nothing could be reviewed (the code does not parse); Verdict is then "not-reviewed".</param>
    public sealed record Review(string Language, string Verdict, string Summary, List<string> Good, List<Finding> Findings, int Hidden, string? Note = null);

    /// <summary>What a rule looks for, for the rule list in the UI and the docs.</summary>
    public sealed record Rule(string Id, string Language, string Severity, string Title);

    /// <summary>What the reviewer is given. Only <paramref name="Code"/> is required.</summary>
    /// <param name="Starter">The step's starting code: unchanged starter lines are the author's, not the learner's.</param>
    /// <param name="Template">A C# step's harness ({{CODE}} marks where the learner's code goes), for the types it declares.</param>
    /// <param name="FreeRun">Playground code: compiled with the playground's implicit usings.</param>
    /// <param name="Framework">A C# step's "framework" ("web", "efcore+web", ...): which implicit usings it compiles with.</param>
    public sealed record Input(string Language, string Code, string? Starter = null, string? Template = null, bool FreeRun = false, bool Passed = false, string? Framework = null);

    public static bool Handles(string? language) => Normal(language) is "csharp" or "sql" or "python" or "typescript" or "javascript";

    public static string Normal(string? language) => (language ?? "").Trim().ToLowerInvariant() switch
    {
        "" or "cs" or "c#" => "csharp",
        "py" => "python",
        "ts" => "typescript",
        "js" or "node" => "javascript",
        "sqlite" => "sql",
        var l => l,
    };

    const int MaxCode = 60_000;
    const int MaxFindings = 14;
    const int MaxNits = 7;

    /// <summary>The offline review.</summary>
    public static Review Run(CSharpRunner? runner, Input input)
    {
        var language = Normal(input.Language);
        var code = (input.Code ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (code.Length > MaxCode) code = code[..MaxCode];
        var findings = new List<Finding>();
        var good = new List<string>();
        try
        {
            switch (language)
            {
                case "csharp": CSharp(runner, input with { Code = code }, findings, good); break;
                case "sql": Sql(code, findings, good); break;
                case "python": Python(code, input.Template, findings, good); break;
                case "typescript": Script(code, typed: true, findings, good); break;
                case "javascript": Script(code, typed: false, findings, good); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A reviewer that crashes on odd code must not take the passing result down with it.
            findings.RemoveAll(f => f.Line < 1 && f.Rule != NotReviewed);
        }
        return Assemble(language, code, input, findings, good);
    }

    static readonly HashSet<string> KeptOnStarterLines = ["todo-comment"];

    static Review Assemble(string language, string code, Input input, List<Finding> findings, List<string> good)
    {
        if (findings.Any(f => f.Rule == NotReviewed))
            return new Review(language, "not-reviewed", "", [], [], 0, "This code does not compile yet, so there is nothing to review. Fix the errors first, then ask again.");
        var lines = code.Split('\n');
        // Lines the learner left exactly as the starter had them are not theirs to answer for.
        var starter = (input.Starter ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length >= 3).ToHashSet(StringComparer.Ordinal);
        bool FromStarter(Finding f) => f.Severity != MustFix && !KeptOnStarterLines.Contains(f.Rule)
            && f.Line >= 1 && f.Line <= lines.Length && starter.Contains(lines[f.Line - 1].Trim());

        var kept = findings
            .Where(f => f.Line >= 1 && f.Line <= lines.Length && !FromStarter(f))
            .GroupBy(f => (f.Rule, f.Line)).Select(g => g.First())
            .OrderBy(f => Rank(f.Severity)).ThenBy(f => f.Line)
            .ToList();
        // A review with thirty nits is noise: every must-fix and should-fix, then the first few nits.
        var shown = kept.Where(f => f.Severity != Nit).Concat(kept.Where(f => f.Severity == Nit).Take(MaxNits)).Take(MaxFindings).ToList();
        var hidden = kept.Count - shown.Count;
        shown = shown.OrderBy(f => f.Line).ThenBy(f => Rank(f.Severity)).ToList();

        var must = shown.Count(f => f.Severity == MustFix);
        var should = shown.Count(f => f.Severity == ShouldFix);
        var nits = shown.Count(f => f.Severity == Nit);
        var verdict = must > 0 ? "changes-requested" : should > 0 ? "approved-with-suggestions" : "approved";
        if (input.Passed && good.Count < 4) good.Add("It does what the exercise asks: every check passes.");
        return new Review(language, verdict, Summarise(must, should, nits, hidden), good.Distinct().Take(4).ToList(), shown, hidden);
    }

    public static int Rank(string severity) => severity switch { MustFix => 0, ShouldFix => 1, _ => 2 };

    static string Summarise(int must, int should, int nits, int hidden)
    {
        if (must + should + nits == 0) return "Nothing to change: this would go through review as it is.";
        var parts = new List<string>();
        if (must > 0) parts.Add($"{must} thing{(must == 1 ? "" : "s")} to fix before this could merge");
        if (should > 0) parts.Add($"{should} change{(should == 1 ? "" : "s")} a reviewer would ask for");
        if (nits > 0) parts.Add($"{nits} nit{(nits == 1 ? "" : "s")}");
        var text = string.Join(", ", parts) + ".";
        text = char.ToUpperInvariant(text[0]) + text[1..];
        if (hidden > 0) text += $" ({hidden} smaller comment{(hidden == 1 ? "" : "s")} left out.)";
        return text;
    }

    /// <summary>One source line, trimmed and cut for quoting.</summary>
    static string Quote(string text)
    {
        var first = text.Replace("\r\n", "\n").Split('\n')[0].Trim();
        var more = text.TrimEnd().Contains('\n');
        if (first.Length > 140) return first[..140] + " …";
        return more ? first + " …" : first;
    }

    // ---------------------------------------------------------------- endpoints

    /// <summary>
    /// A review request. For a lesson step the step is looked up on the server (Track / Module / Lesson / Step), so its
    /// prompt, starter, template and reference solution never have to come from the browser. Without one it is free
    /// code in <paramref name="Language"/> (the playground, a kata).
    /// </summary>
    public sealed record Request(string? Track, string? Module, string? Lesson, int? Step, string? Code, string? Dream = null,
        string? Language = null, string? Task = null, Dictionary<string, Pacing.UsesInput>? Uses = null);

    sealed record Resolved(string Language, JsonObject? Step, string Key);

    static Resolved? Resolve(Content content, Request req)
    {
        if (req.Track is { Length: > 0 } track && req.Module is { Length: > 0 } module && req.Lesson is { Length: > 0 } lessonId && req.Step is { } idx)
        {
            var lesson = content.Lesson(track, module, lessonId, req.Dream);
            if ((lesson?["steps"] as JsonArray)?.ElementAtOrDefault(idx) is not JsonObject step || (string?)step["type"] != "code") return null;
            return new(Normal(content.Language(track, module)), step, $"{track}/{module}/{lessonId}");
        }
        return new(Normal(req.Language), null, "");
    }

    static Input InputOf(Resolved r, Request req) => r.Step is { } step
        ? new(r.Language, req.Code ?? "", Builds.Text(step["starter"]), Builds.Text(step["template"]), FreeRun: false, Passed: true, Framework: (string?)step["framework"])
        : new(r.Language, req.Code ?? "", FreeRun: true);

    /// <summary>Does this code pass the step's own checks right now? Graded exactly as /api/check grades it.</summary>
    public static async Task<bool> Passes(Content content, Checker checker, LangRunner langs, Request req, JsonObject step, string language)
    {
        var uses = Pacing.UsesOf(step).Count > 0
            ? Pacing.Resolve(content, content.Tracks(), req.Track!, $"{req.Track}/{req.Module}/{req.Lesson}", req.Step ?? 0, step, req.Dream, req.Uses)
            : null;
        var result = await Pacing.Grade(checker, langs, language, step, req.Code ?? "", uses?.Files);
        return result.Passed;
    }

    public static void Map(WebApplication app, Content content, CSharpRunner runner, Checker checker, LangRunner langs, string stateDir, JsonSerializerOptions json)
    {
        // The offline review. Stateless: nothing about the learner is stored.
        app.MapPost("/api/review", (Request req) =>
        {
            if (Resolve(content, req) is not { } r) return Results.NotFound();
            if (!Handles(r.Language)) return Results.Json(new { unsupported = true, language = r.Language }, json);
            var review = Run(runner, InputOf(r, req));
            return Results.Json(new
            {
                review.Language, review.Verdict, review.Summary, review.Good, review.Findings, review.Hidden, review.Note,
                hasReference = r.Step is { } s && !string.IsNullOrWhiteSpace(Builds.Text(s["solution"])),
                aiAvailable = Tutor.HasKey(stateDir), model = Tutor.Model,
                rules = Rules.Count(x => x.Language == r.Language),
            }, json);
        });

        // The reference solution beside the learner's code. Only for code that passes: the step is graded again here,
        // so this endpoint cannot be used to read a solution before solving the step.
        app.MapPost("/api/review/compare", async (Request req) =>
        {
            if (Resolve(content, req) is not { Step: { } step } r) return Results.NotFound();
            if (Builds.Text(step["solution"]) is not { } solution || string.IsNullOrWhiteSpace(solution))
                return Results.Json(new { error = "This step has no reference solution." }, json);
            if (!await Passes(content, checker, langs, req, step, r.Language))
                return Results.Json(new { error = "The reference solution unlocks once your code passes the checks. Run the checks again." }, json);
            return Results.Json(Compare(runner, r.Language, req.Code ?? "", solution, InputOf(r, req)), json);
        });

        // The AI review, through the tutor's client. Only with a saved key; a lesson step must pass first.
        app.MapPost("/api/review/ai", async (Request req) =>
        {
            if (Tutor.KeyOf(stateDir) is not { } key) return Results.Json(new { error = "No API key is set. Add one in Profile → Settings to ask the AI reviewer." }, json);
            if (Resolve(content, req) is not { } r) return Results.NotFound();
            if (r.Step is { } step && !await Passes(content, checker, langs, req, step, r.Language))
                return Results.Json(new { error = "The AI review is for code that passes the checks. Run the checks again." }, json);
            var input = InputOf(r, req);
            var offline = Handles(r.Language) ? Run(runner, input) : null;
            var task = r.Step is { } st ? Builds.Text(st["prompt"]) : req.Task;
            var (ai, error) = await AskAi(key, new AiRequest(r.Language, input.Code, task, offline?.Findings ?? [], Graded: r.Step is not null));
            return Results.Json(new { review = ai, error, model = Tutor.Model }, json);
        });
    }
}
