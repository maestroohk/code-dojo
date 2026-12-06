using System.Text.Json.Nodes;

namespace CodeDojo;

/// <summary>
/// Interview problems (tracks/interview): code steps that carry a "problem" object. They are written once, in the
/// lessons, and also served on the Katas page under the Interview filter as katas with the id "iv-&lt;problem id&gt;",
/// so the timer, personal bests, history and spaced retries of katas (ui/katas.js) apply to them unchanged, and the
/// mock interview (ui/interview.js) draws its problems from them.
///
///   "problem": {
///     "id": "pair-sum-sorted",                 unique in the track; the kata id is "iv-pair-sum-sorted"
///     "summary": "One line for the list.",
///     "difficulty": "easy" | "medium" | "hard",
///     "minutes": 10..45,                       a fair interview time for it
///     "pattern": "Two pointers",
///     "complexity": { "time": "O(n)", "space": "O(1)", "why": "Each step moves a pointer inwards." },
///     "naive": [lines],                        a correct but too slow solution: must fail a "Performance:" row (Dojo.Fast)
///     "wrong": [[lines], ...],                 plausible bugs: each must fail the hidden tests
///     "trace": { "call": [lines], "types": [lines], "view": {...} }   the reference solution in motion on a small input:
///                                          the traced program is call + solution + types (ui/codetrace.js, traceviews.js)
///   }
///
/// Rows of the hidden tests named "Edge case: ..." are counted as edge cases in the mock interview rubric, and rows named
/// "Performance: ..." (written by Dojo.Fast) as the performance check.
/// </summary>
public static class Interview
{
    public const string Track = "interview";
    public const string Prefix = "iv-";
    public static readonly string[] Difficulties = ["easy", "medium", "hard"];

    public record Problem(string Id, string LessonKey, int Step, string ModuleTitle, JsonObject Lesson, JsonObject StepObj, JsonObject Meta);

    /// <summary>Every problem in the interview track, in teaching order.</summary>
    public static List<Problem> All(Content content)
    {
        var list = new List<Problem>();
        var track = content.Tracks().OfType<JsonObject>().FirstOrDefault(t => (string?)t["id"] == Track);
        if (track is null) return list;
        foreach (var module in (track["modules"] as JsonArray ?? []).OfType<JsonObject>())
        foreach (var meta in (module["lessons"] as JsonArray ?? []).OfType<JsonObject>())
        {
            JsonObject? lesson;
            try { lesson = content.Lesson(Track, (string)module["id"]!, (string)meta["id"]!); } catch { continue; }
            if (lesson is null) continue;
            var steps = lesson["steps"] as JsonArray ?? [];
            for (var i = 0; i < steps.Count; i++)
                if (steps[i] is JsonObject s && (string?)s["type"] == "code" && s["problem"] is JsonObject p && (string?)p["id"] is { Length: > 0 } id)
                    list.Add(new(id, $"{Track}/{module["id"]}/{meta["id"]}", i, (string?)module["title"] ?? "", lesson, s, p));
        }
        return list;
    }

    static string? Lines(JsonNode? n) => n switch
    {
        JsonArray a when a.All(x => x is JsonValue) => string.Join("\n", a.Select(x => (string?)x)),
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        _ => null,
    };

    /// <summary>The problem as a kata (Katas.cs): grading fields from the step, timing fields from "problem".</summary>
    public static JsonObject AsKata(Problem p)
    {
        var s = p.StepObj;
        var k = new JsonObject
        {
            ["id"] = Prefix + p.Id,
            ["type"] = "code",
            ["source"] = "interview",
            ["title"] = s["title"]?.DeepClone(),
            ["summary"] = p.Meta["summary"]?.DeepClone(),
            ["language"] = "csharp",
            ["difficulty"] = p.Meta["difficulty"]?.DeepClone(),
            ["minutes"] = p.Meta["minutes"]?.DeepClone(),
            ["pattern"] = p.Meta["pattern"]?.DeepClone(),
            ["tags"] = new JsonArray((string?)p.Meta["pattern"] ?? "interview"),
            ["lesson"] = p.LessonKey,
            ["lessonTitle"] = p.Lesson["title"]?.DeepClone(),
            ["module"] = p.ModuleTitle,
            ["complexity"] = p.Meta["complexity"]?.DeepClone(),
            ["trace"] = TraceSpec(p.StepObj),
        };
        foreach (var key in new[] { "prompt", "starter", "solution", "hints", "template", "tests", "require", "forbid" })
            if (s[key] is { } v) k[key] = v.DeepClone();
        var wrong = new JsonArray();
        if (Lines(p.Meta["naive"]) is { } naive) wrong.Add(naive);
        foreach (var w in p.Meta["wrong"] as JsonArray ?? []) if (Lines(w) is { } text) wrong.Add(text);
        k["wrong"] = wrong;
        return k;
    }

    /// <summary>The trace of the reference solution as a Code in motion spec: { code, stdin, view }.</summary>
    public static JsonObject? TraceSpec(JsonObject step)
    {
        if (step["problem"]?["trace"] is not JsonObject t) return null;
        var code = Lines(t["code"]) ?? string.Join("\n", new[] { Lines(t["call"]), Lines(step["solution"]), Lines(t["types"]) }.Where(x => x is not null));
        return new JsonObject { ["code"] = code, ["stdin"] = t["stdin"]?.DeepClone(), ["view"] = t["view"]?.DeepClone() };
    }

    public static JsonObject? Kata(Content content, string id) =>
        id.StartsWith(Prefix) && All(content).FirstOrDefault(p => Prefix + p.Id == id) is { } p ? AsKata(p) : null;

    // ------------------------------------------------------------ dojo validate

    /// <summary>
    /// Lints the "problem" of a code step and proves its tests bite: the naive solution must fail on a performance row
    /// (and should pass every other row, or it is wrong rather than slow), every wrong answer must fail, and the trace of
    /// the reference solution must run.
    /// </summary>
    public static async Task Validate(JsonObject step, Func<string, Task<CheckResult>> grade, CSharpRunner runner,
        HashSet<string> seenIds, Action<string> error, Action<string> warn)
    {
        if (step["problem"] is not JsonObject p) return;
        var id = (string?)p["id"] ?? "";
        if (!Content.SafeSegment(id)) error("problem \"id\" must be lowercase letters, digits and dashes");
        else if (!seenIds.Add(id)) error($"problem id \"{id}\" is used twice");
        foreach (var key in new[] { "summary", "pattern" })
            if (string.IsNullOrWhiteSpace((string?)p[key])) error($"problem needs \"{key}\"");
        if (!Difficulties.Contains((string?)p["difficulty"] ?? "")) error("problem \"difficulty\" must be easy, medium or hard");
        if (p["minutes"] is not JsonValue mv || !mv.TryGetValue<int>(out var minutes) || minutes < 10 || minutes > 45)
            error("problem \"minutes\" must be a whole number from 10 to 45");
        if (p["complexity"] is not JsonObject cx || string.IsNullOrWhiteSpace((string?)cx["time"]) || string.IsNullOrWhiteSpace((string?)cx["space"]))
            error("problem needs \"complexity\": { \"time\", \"space\" }");
        if (step["hints"] is not JsonArray { Count: >= 2 }) error("a problem needs 2 or 3 progressive hints");
        if (step["template"] is not { } tpl) { error("a problem is graded by a \"template\""); return; }
        var template = Lines(tpl) ?? "";
        var perf = template.Contains("Dojo.Fast");
        if (!template.Contains("Edge case:")) warn("no row named \"Edge case: ...\" (the mock interview rubric counts them)");

        if (Lines(p["naive"]) is { } naive)
        {
            if (!perf) error("\"naive\" is given but the template has no Dojo.Fast performance check to reject it");
            var r = await grade(naive);
            var perfRows = r.Tests.Where(t => t.Name.StartsWith("Performance: ")).ToList();
            if (!r.Compiled) error("the naive solution does not compile: " + string.Join("; ", r.Diagnostics.Where(d => d.Severity == "error").Select(d => d.Message)));
            else if (r.Passed) error("the naive solution passes: the performance test does not reject the slower complexity (use a larger input)");
            else if (!perfRows.Any(t => !t.Pass)) error("the naive solution fails, but not on a \"Performance:\" row: " + string.Join("; ", r.Tests.Where(t => !t.Pass).Select(t => t.Name)));
            else if (r.Tests.Where(t => !t.Pass && !t.Name.StartsWith("Performance: ")).Select(t => t.Name).ToList() is { Count: > 0 } bad)
                warn("the naive solution should be correct but slow, yet it also fails: " + string.Join("; ", bad));
        }
        else if (perf) warn("the template has a performance check but no \"naive\" solution proves it rejects a slower one");

        var n = 0;
        foreach (var w in p["wrong"] as JsonArray ?? [])
        {
            n++;
            if (Lines(w) is not { } text) { error($"wrong answer {n} must be a string or an array of lines"); continue; }
            if ((await grade(text)).Passed) error($"wrong answer {n} passes the hidden tests: add a test that catches it");
        }

        if (TraceSpec(step) is { } trace)
        {
            var code = (string?)trace["code"];
            var t = await CodeTrace.Run(runner, new(code, (string?)trace["stdin"]));
            if (t.Error is not null) error("problem trace: " + t.Error + " " + string.Join(" ", t.Diagnostics.Where(d => d.Severity == "error").Select(d => $"line {d.Line}: {d.Message}")));
            else if (t.Truncated) warn("problem trace: stopped after the step limit; use a smaller example");
            foreach (var msg in CheckView(trace, t)) error("problem trace: " + msg);
        }
        else error("a problem needs a \"trace\" of the reference solution on a small input");
    }

    /// <summary>The names a trace "view" draws must be variables the trace actually shows (else the picture is empty).</summary>
    public static IEnumerable<string> CheckView(JsonObject trace, CodeTrace.Response run)
    {
        if (trace["view"] is not JsonObject view) yield break;
        var seen = new HashSet<string>();
        var frames = new HashSet<string>();
        foreach (var step in run.Steps.OfType<JsonObject>())
        {
            foreach (var v in step["v"] as JsonArray ?? []) if ((string?)v?["n"] is { } name) seen.Add(name);
            foreach (var f in step["s"] as JsonArray ?? []) if ((string?)f is { } fn) frames.Add(fn);
        }
        IEnumerable<string> Names(JsonNode? n) => n switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => [s],
            JsonArray a => a.SelectMany(Names),
            JsonObject o => Names(o["name"]).Concat(Names(o["pointers"])).Concat(Names(o["window"])),
            _ => [],
        };
        var names = new List<string>();
        foreach (var key in new[] { "array", "arrays", "pointers", "window", "stack", "queue", "table", "cell", "labels", "heap", "forest", "chains", "args" })
            names.AddRange(Names(view[key]));
        foreach (var name in names.Distinct())
            if (!seen.Contains(name)) yield return $"view names \"{name}\", but no traced step has a variable with that name";
        if ((string?)view["calls"] is { } fnName && !frames.Contains(fnName)) yield return $"view \"calls\" names {fnName}, but it is never called";
    }
}
