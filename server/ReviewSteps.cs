using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CodeDojo;

/// <summary>
/// Code review practice: the "review" lesson step and the review lab (format: tracks/AUTHORING.md, "review").
/// A step holds a pull request (title, description, files as unified diffs) and the issues a senior reviewer would
/// raise, each anchored to a line of the diff by a piece of its text. The learner comments on lines, picks a verdict
/// and submits; this file parses the diffs, grades the review and is what `dojo validate` checks an exercise with.
///
///   ParseDiff   unified diff text -> hunks and rows with old/new line numbers (strict: counts and offsets must agree)
///   Load        a step -> files, issues and "fine" spots resolved to rows, plus every problem found on the way
///   Grade       comments + verdict -> which issues were caught, false alarms, whether the verdict fits, a score
///   ForLearner  the step as the page gets it: parsed diffs, no issues, no verdict
///
/// Grading lives here only. The page (ui/reviewstep.js) draws what this returns.
/// </summary>
public static partial class ReviewSteps
{
    public static readonly string[] Categories = ["bug", "security", "performance", "design", "tests", "readability"];
    public static readonly string[] Severities = ["blocking", "should-fix", "nit"];
    public static readonly string[] Verdicts = ["approve", "comment", "request-changes"];

    /// <summary>A comment this many rows away from an issue still counts as being about it.</summary>
    public const int Tolerance = 2;
    const int HunkGap = 1000;

    // ------------------------------------------------------------------------------------------------ diffs

    /// <summary>One line of a diff. Kind is "ctx", "add" or "del"; Index is its position in the file's diff (each hunk starts HunkGap after the one before, so rows of different hunks are never "near" each other).</summary>
    public record Row(string Kind, int? Old, int? New, string Text, int Index);
    public record Hunk(int OldStart, int OldCount, int NewStart, int NewCount, string Section, List<Row> Rows);
    public record DiffFile(string Path, string? OldPath, string Status, string Lang, List<Hunk> Hunks, int Additions, int Deletions)
    {
        public IEnumerable<Row> Rows => Hunks.SelectMany(h => h.Rows);
    }

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@ ?(.*)$")]
    private static partial Regex HunkRe();

    /// <summary>
    /// Parses unified diff text. Git's file header lines before the first hunk are skipped. A hunk header may leave its
    /// counts out ("@@ -12 +12 @@"): they are then counted from the body. Counts that are given must be right, hunks
    /// must be in order and must not overlap, and the new start must follow from the old start and the lines added and
    /// removed so far, exactly as in a real diff. An empty line inside a hunk is an empty context line.
    /// </summary>
    public static List<Hunk> ParseDiff(IEnumerable<string> lines)
    {
        var hunks = new List<Hunk>();
        List<Row>? rows = null;
        int oldStart = 0, newStart = 0, oldAt = 0, newAt = 0, n = 0, index = 0;
        int? oldSaid = null, newSaid = null;
        var section = "";
        var delta = 0;   // lines added minus lines removed in the hunks so far
        int prevOldEnd = 0, prevNewEnd = 0;

        void Close()
        {
            if (rows is null) return;
            var oldCount = rows.Count(r => r.Kind != "add");
            var newCount = rows.Count(r => r.Kind != "del");
            var header = $"@@ -{oldStart} +{newStart} @@";
            if (rows.All(r => r.Kind == "ctx")) throw new FormatException($"hunk {header} changes nothing: it needs at least one + or - line");
            if (oldSaid is { } os && os != oldCount) throw new FormatException($"hunk {header}: the header says {os} old lines, the body has {oldCount}");
            if (newSaid is { } ns && ns != newCount) throw new FormatException($"hunk {header}: the header says {ns} new lines, the body has {newCount}");
            // A side with no lines names the line before the change (git writes -0,0 for a new file).
            var firstOld = oldCount == 0 ? oldStart + 1 : oldStart;
            var firstNew = newCount == 0 ? newStart + 1 : newStart;
            if (firstOld < 1 || firstNew < 1) throw new FormatException($"hunk {header}: line numbers start at 1");
            if (firstOld <= prevOldEnd || firstNew <= prevNewEnd) throw new FormatException($"hunk {header} overlaps the hunk before it (or is out of order)");
            if (firstNew - firstOld != delta)
                throw new FormatException($"hunk {header}: the new start should be {firstOld + delta} (old start {firstOld} {(delta >= 0 ? "plus" : "minus")} the {Math.Abs(delta)} lines the earlier hunks {(delta >= 0 ? "added" : "removed")})");
            prevOldEnd = firstOld + oldCount - 1;
            prevNewEnd = firstNew + newCount - 1;
            delta += newCount - oldCount;
            hunks.Add(new(oldStart, oldCount, newStart, newCount, section, rows));
            rows = null;
        }

        foreach (var raw in lines)
        {
            n++;
            var line = raw.TrimEnd('\r');
            if (HunkRe().Match(line) is { Success: true } m)
            {
                Close();
                oldStart = int.Parse(m.Groups[1].Value);
                newStart = int.Parse(m.Groups[3].Value);
                oldSaid = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : null;
                newSaid = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : null;
                section = m.Groups[5].Value.Trim();
                // "-0,0" and "+0,0": the side is empty, so its first real line would be 1.
                oldAt = oldStart == 0 ? 1 : oldStart;
                newAt = newStart == 0 ? 1 : newStart;
                rows = [];
                index = hunks.Count * HunkGap;
                continue;
            }
            if (rows is null)
            {
                // Before the first hunk: git's header ("diff --git", "index", "---", "+++", modes) or blank lines.
                if (line.Length == 0 || line.StartsWith("diff ") || line.StartsWith("index ") || line.StartsWith("--- ") || line.StartsWith("+++ ")
                    || line.StartsWith("new file") || line.StartsWith("deleted file") || line.StartsWith("similarity ") || line.StartsWith("rename ")
                    || line.StartsWith("old mode") || line.StartsWith("new mode")) continue;
                throw new FormatException($"diff line {n}: expected a hunk header like \"@@ -12,7 +12,9 @@\" but found \"{Clip(line)}\"");
            }
            if (line.StartsWith('\\')) continue;   // "\ No newline at end of file"
            if (line.StartsWith("@@")) throw new FormatException($"diff line {n}: \"{Clip(line)}\" is not a valid hunk header (write \"@@ -OLD +NEW @@\" or \"@@ -OLD,COUNT +NEW,COUNT @@\")");
            var (kind, text) = line.Length == 0 ? ("ctx", "") : line[0] switch
            {
                ' ' => ("ctx", line[1..]),
                '+' => ("add", line[1..]),
                '-' => ("del", line[1..]),
                _ => throw new FormatException($"diff line {n}: every line in a hunk starts with a space, + or - but this one is \"{Clip(line)}\""),
            };
            if (text.Contains('\t')) throw new FormatException($"diff line {n}: contains a tab; indent with spaces so the diff lines up");
            rows.Add(new(kind, kind == "add" ? null : oldAt, kind == "del" ? null : newAt, text, index++));
            if (kind != "add") oldAt++;
            if (kind != "del") newAt++;
        }
        Close();
        if (hunks.Count == 0) throw new FormatException("the diff has no hunks");
        return hunks;
    }

    static string Clip(string s) => s.Length > 60 ? s[..60] + "…" : s;

    /// <summary>The header a real tool would print for this hunk, counts included.</summary>
    public static string Header(Hunk h) => $"@@ -{h.OldStart},{h.OldCount} +{h.NewStart},{h.NewCount} @@{(h.Section.Length > 0 ? " " + h.Section : "")}";

    // ------------------------------------------------------------------------------------------------ exercises

    /// <summary>A place in a diff: lines Start..End on Side ("new" or "old") of File; First..Last are the rows' indexes.</summary>
    public sealed record Anchor(string File, string Side, int Start, int End, int First, int Last);
    public sealed record Issue(string Id, Anchor? At, List<Anchor> Also, string Category, List<string> Accept, string Severity,
        string Title, string Why, string? Suggestion, List<string> Original);
    public sealed record FineSpot(Anchor At, string Why);
    public sealed record Exercise(string Id, List<DiffFile> Files, List<Issue> Issues, List<FineSpot> Fine, bool Clean, List<string> Accepted);

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    /// <summary>A text field: one string or an array of lines.</summary>
    static string? Text(JsonNode? n) => n switch
    {
        JsonArray a when a.All(l => l is JsonValue lv && lv.TryGetValue<string>(out _)) => string.Join("\n", a.Select(l => (string)l!)),
        _ => Str(n),
    };
    static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    static readonly Dictionary<string, string> LangByExt = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp", [".ts"] = "typescript", [".tsx"] = "typescript", [".js"] = "javascript", [".py"] = "python", [".sql"] = "sql",
        [".yml"] = "yaml", [".yaml"] = "yaml", [".tf"] = "hcl", [".json"] = "plain", [".md"] = "plain", [".csproj"] = "xml", [".sh"] = "bash",
    };

    /// <summary>Parses the "files" of a step or card. Problems are added to the list; a file that does not parse is left out.</summary>
    public static List<DiffFile> Files(JsonNode? node, List<string> problems)
    {
        var files = new List<DiffFile>();
        if (node is not JsonArray arr || arr.Count == 0) { problems.Add("needs \"files\": at least one file with a \"path\" and a \"diff\""); return files; }
        foreach (var item in arr)
        {
            if (item is not JsonObject f || Str(f["path"]) is not { Length: > 0 } path) { problems.Add("every file needs a \"path\""); continue; }
            if (files.Any(x => x.Path == path)) { problems.Add($"{path} is listed twice"); continue; }
            var status = Str(f["status"]) ?? "modified";
            if (status is not ("modified" or "added" or "deleted" or "renamed")) { problems.Add($"{path}: \"status\" is modified, added, deleted or renamed"); continue; }
            var oldPath = Str(f["oldPath"]);
            if (status == "renamed" && oldPath is not { Length: > 0 }) problems.Add($"{path}: a renamed file needs \"oldPath\"");
            var diffLines = f["diff"] switch
            {
                JsonArray a when a.All(l => Str(l) is not null) => a.Select(l => (string)l!).ToList(),
                JsonValue when Str(f["diff"]) is { } s => s.Replace("\r\n", "\n").Split('\n').ToList(),
                _ => null,
            };
            if (diffLines is null) { problems.Add($"{path}: needs \"diff\" (an array of unified diff lines)"); continue; }
            List<Hunk> hunks;
            try { hunks = ParseDiff(diffLines); }
            catch (FormatException e) { problems.Add($"{path}: {e.Message}"); continue; }
            var all = hunks.SelectMany(h => h.Rows).ToList();
            if (status == "added" && (all.Any(r => r.Kind != "add") || hunks.Count != 1 || hunks[0].NewStart != 1))
                problems.Add($"{path}: an added file is one hunk of + lines starting at line 1 (\"@@ -0,0 +1 @@\")");
            if (status == "deleted" && (all.Any(r => r.Kind != "del") || hunks.Count != 1 || hunks[0].OldStart != 1))
                problems.Add($"{path}: a deleted file is one hunk of - lines starting at line 1 (\"@@ -1 +0,0 @@\")");
            var lang = Str(f["lang"]) ?? (Path.GetFileName(path).StartsWith("Dockerfile", StringComparison.OrdinalIgnoreCase) ? "bash"
                : LangByExt.GetValueOrDefault(Path.GetExtension(path), "plain"));
            files.Add(new(path, oldPath, status, lang, hunks, all.Count(r => r.Kind == "add"), all.Count(r => r.Kind == "del")));
        }
        return files;
    }

    /// <summary>
    /// Finds the rows an anchor names: { "file", "match" (text found in exactly one line) or "line", "side": "new" | "old",
    /// "lines": how many, or "through": text of the last line }. The new side is added and context lines; the old side is removed lines.
    /// </summary>
    public static Anchor? Resolve(JsonObject at, List<DiffFile> files, string what, List<string> problems)
    {
        var path = Str(at["file"]);
        if (files.FirstOrDefault(f => f.Path == path) is not { } file) { problems.Add($"{what}: there is no file \"{path}\" in this pull request"); return null; }
        var side = Str(at["side"]) ?? "new";
        if (side is not ("new" or "old")) { problems.Add($"{what}: \"side\" is \"new\" (added and unchanged lines) or \"old\" (removed lines)"); return null; }
        var rows = file.Rows.Where(r => side == "new" ? r.New is not null : r.Kind == "del").ToList();
        int Line(Row r) => (side == "new" ? r.New : r.Old)!.Value;
        var sideName = side == "new" ? "the new side (added or unchanged lines)" : "the old side (removed lines)";

        int startAt;
        if (Str(at["match"]) is { Length: > 0 } match)
        {
            var hits = rows.Select((r, i) => (r, i)).Where(x => x.r.Text.Contains(match, StringComparison.Ordinal)).ToList();
            if (hits.Count == 0) { problems.Add($"{what}: no line on {sideName} of {path} contains \"{Clip(match)}\""); return null; }
            if (hits.Count > 1) { problems.Add($"{what}: \"{Clip(match)}\" is found in {hits.Count} lines of {path} (lines {string.Join(", ", hits.Select(x => Line(x.r)))}): make \"match\" longer so it names one"); return null; }
            startAt = hits[0].i;
        }
        else if (Int(at["line"]) is { } lineNo)
        {
            startAt = rows.FindIndex(r => Line(r) == lineNo);
            if (startAt < 0) { problems.Add($"{what}: line {lineNo} is not on {sideName} of the diff of {path}"); return null; }
        }
        else { problems.Add($"{what}: needs \"match\" (text of the line) or \"line\""); return null; }

        var endAt = startAt;
        if (Str(at["through"]) is { Length: > 0 } through)
        {
            endAt = rows.FindIndex(startAt, r => r.Text.Contains(through, StringComparison.Ordinal));
            if (endAt < 0) { problems.Add($"{what}: no line at or after the match contains \"{Clip(through)}\" (\"through\")"); return null; }
        }
        else if (at["lines"] is not null)
        {
            if (Int(at["lines"]) is not { } count || count < 1) { problems.Add($"{what}: \"lines\" is a count of 1 or more"); return null; }
            endAt = startAt + count - 1;
            if (endAt >= rows.Count) { problems.Add($"{what}: \"lines\": {count} runs past the end of the diff"); return null; }
        }
        if (rows[endAt].Index / HunkGap != rows[startAt].Index / HunkGap) { problems.Add($"{what}: the range crosses into another hunk; keep it inside one"); return null; }
        if (endAt - startAt > 40) { problems.Add($"{what}: the range is {endAt - startAt + 1} lines long; point at the lines that matter"); return null; }
        return new(file.Path, side, Line(rows[startAt]), Line(rows[endAt]), rows[startAt].Index, rows[endAt].Index);
    }

    /// <summary>Reads a review step. The exercise is null when its files cannot be read at all; every problem is listed either way.</summary>
    public static (Exercise? Exercise, List<string> Problems) Load(JsonObject step)
    {
        var problems = new List<string>();
        var id = Str(step["id"]) ?? "";
        if (!IdRe().IsMatch(id)) problems.Add("needs an \"id\": lowercase letters, digits and dashes, unique across all review exercises (it is the lab's address and the learner's saved progress)");
        var files = Files(step["files"], problems);
        if (files.Count == 0) return (null, problems);

        var issues = new List<Issue>();
        foreach (var (node, n) in (step["issues"] as JsonArray ?? []).Select((x, i) => (x, i + 1)))
        {
            if (node is not JsonObject o) { problems.Add($"issue {n} is not an object"); continue; }
            var issueId = Str(o["id"]) ?? $"issue-{n}";
            var what = $"issue \"{issueId}\"";
            if (issues.Any(i => i.Id == issueId)) problems.Add($"{what}: the id is used twice");
            var category = Str(o["category"]) ?? "";
            if (!Categories.Contains(category)) problems.Add($"{what}: \"category\" must be one of {string.Join(", ", Categories)}");
            var severity = Str(o["severity"]) ?? "";
            if (!Severities.Contains(severity)) problems.Add($"{what}: \"severity\" must be one of {string.Join(", ", Severities)}");
            var accept = (o["accept"] as JsonArray ?? []).Select(a => Str(a) ?? "").ToList();
            foreach (var a in accept) if (!Categories.Contains(a)) problems.Add($"{what}: \"accept\" lists \"{a}\", which is not a category");
            if (Str(o["title"]) is not { Length: > 0 } title) { problems.Add($"{what}: needs a \"title\" (the comment's first line)"); title = ""; }
            if (Text(o["why"]) is not { Length: > 0 } why) { problems.Add($"{what}: needs \"why\" (why it matters, as the reviewer would explain it)"); why = ""; }

            // An issue without "file" is about the pull request as a whole (missing tests, too large, no description).
            Anchor? at = null;
            if (o["file"] is not null) { at = Resolve(o, files, what, problems); if (at is null) continue; }
            else if (o["match"] is not null || o["line"] is not null) { problems.Add($"{what}: has \"match\" or \"line\" but no \"file\""); continue; }
            var also = new List<Anchor>();
            foreach (var alt in (o["also"] as JsonArray ?? []).OfType<JsonObject>())
                if (Resolve(alt, files, $"{what} \"also\"", problems) is { } a) also.Add(a);

            var suggestion = Text(o["suggestion"]);
            var original = new List<string>();
            if (suggestion is not null)
            {
                if (at is null || at.Side != "new") { problems.Add($"{what}: a \"suggestion\" replaces lines on the new side, so the issue needs a \"file\" and a new-side anchor"); suggestion = null; }
                else original = files.First(f => f.Path == at.File).Rows.Where(r => r.New is not null && r.Index >= at.First && r.Index <= at.Last).Select(r => r.Text).ToList();
            }
            if (Categories.Contains(category) && Severities.Contains(severity))
                issues.Add(new(issueId, at, also, category, accept, severity, title, why, suggestion, original));
        }

        var fine = new List<FineSpot>();
        foreach (var (node, n) in (step["fine"] as JsonArray ?? []).Select((x, i) => (x, i + 1)))
        {
            if (node is not JsonObject o) { problems.Add($"fine spot {n} is not an object"); continue; }
            if (Text(o["why"]) is not { Length: > 0 } why) { problems.Add($"fine spot {n}: needs \"why\" (why this code is OK)"); continue; }
            if (Resolve(o, files, $"fine spot {n}", problems) is not { } at) continue;
            if (issues.SelectMany(Anchors).Any(a => a.File == at.File && a.First <= at.Last && at.First <= a.Last))
                problems.Add($"fine spot {n} ({at.File} line {at.Start}) overlaps an issue: a line cannot be both fine and flagged");
            fine.Add(new(at, why));
        }

        var clean = step["clean"] is JsonValue cv && cv.TryGetValue<bool>(out var cb) && cb;
        if (clean && issues.Count > 0) problems.Add("\"clean\": true says there is nothing to flag, but the step has issues");
        if (!clean && issues.Count == 0 && problems.Count == 0) problems.Add("needs at least one issue, or \"clean\": true for a pull request that should simply be approved");

        // The verdict: what the severities imply, unless the step narrows it. It must agree with them either way.
        var blocking = issues.Any(i => i.Severity == "blocking");
        var shouldFix = issues.Any(i => i.Severity == "should-fix");
        List<string> implied = blocking ? ["request-changes"] : shouldFix ? ["comment", "approve"] : ["approve"];
        var accepted = step["verdict"] switch
        {
            null => implied,
            JsonArray a => a.Select(v => Str(v) ?? "").ToList(),
            var v => [Str(v) ?? ""],
        };
        foreach (var v in accepted) if (!Verdicts.Contains(v)) problems.Add($"\"verdict\": \"{v}\" is not one of {string.Join(", ", Verdicts)}");
        if (accepted.Count == 0) problems.Add("\"verdict\" is empty");
        if (blocking && !accepted.SequenceEqual(["request-changes"])) problems.Add("\"verdict\" must be \"request-changes\": the step has a blocking issue");
        if (!blocking && accepted.Contains("request-changes")) problems.Add("\"verdict\" accepts \"request-changes\" but no issue is blocking: make one blocking or do not block the merge");
        if (!blocking && !shouldFix && !accepted.SequenceEqual(["approve"])) problems.Add("\"verdict\" must be \"approve\": a pull request with only nits (or nothing) to flag should be approved");

        return (new(id, files, issues, fine, clean, accepted), problems);
    }

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex IdRe();

    static IEnumerable<Anchor> Anchors(Issue i) => i.At is null ? i.Also : i.Also.Prepend(i.At);

    // ------------------------------------------------------------------------------------------------ grading

    /// <summary>A review comment: on a line (or lines Line..EndLine) of a file, or on the pull request as a whole (File null).</summary>
    public record Comment(string? File, int Line = 0, string? Side = null, int? EndLine = null, string? EndSide = null, string? Category = null, string? Text = null);

    public record IssueOut(string Id, string? File, string? Side, int Start, int End, string Category, string Severity, string Title, string Why,
        string? Suggestion, List<string> Original, bool Found, bool CategoryOk, List<int> By);
    /// <summary>Outcome: "hit" (about a seeded issue), "fine" (on code that is OK, with the reason), "extra" (on nothing seeded),
    /// "general" (a pull-request comment that matches nothing) or "invalid" (not a line of the diff).</summary>
    public record CommentOut(int Index, string Outcome, string? Issue, string? Note);
    public record VerdictOut(string? Given, bool Ok, List<string> Accepted, string Note);
    public record MissingOut(string? File, int Count);
    public record FineOut(string File, string Side, int Start, int End, string Why);
    public record Result(bool Passed, int Score, int Stars, int Found, int Total, int BlockingFound, int BlockingTotal, int FalseAlarms,
        VerdictOut Verdict, List<CommentOut> Comments, List<MissingOut> Missing, string Summary)
    {
        /// <summary>True when the answer key is included: the issues, the fine spots, the accepted verdicts.</summary>
        public bool Full { get; init; }
        public bool? Clean { get; init; }
        public List<IssueOut> Issues { get; init; } = [];
        public List<FineOut> Fine { get; init; } = [];
    }

    static int Weight(string severity) => severity switch { "blocking" => 3, "should-fix" => 2, _ => 1 };

    /// <summary>The rows a comment covers in its file, or null when it names a line that is not in the diff.</summary>
    static (int First, int Last)? RowsOf(Comment c, DiffFile file)
    {
        Row? Find(string? side, int line) => side == "old"
            ? file.Rows.FirstOrDefault(r => r.Old == line && r.Kind != "add")
            : file.Rows.FirstOrDefault(r => r.New == line);
        if (Find(c.Side, c.Line) is not { } a) return null;
        var b = c.EndLine is { } end ? Find(c.EndSide ?? c.Side, end) : a;
        if (b is null) return null;
        return (Math.Min(a.Index, b.Index), Math.Max(a.Index, b.Index));
    }

    /// <summary>Rows between two ranges: 0 when they overlap.</summary>
    static int Gap((int First, int Last) x, Anchor a) => x.First > a.Last ? x.First - a.Last : a.First > x.Last ? a.First - x.Last : 0;

    /// <summary>
    /// Grades a review. A line comment is about an issue when it overlaps the issue's lines, or sits within
    /// <see cref="Tolerance"/> rows of it and nothing else is closer; the category does not have to agree (a wrong one costs
    /// a little). A comment on the pull request as a whole matches a whole-PR issue of its category. Comments on anything
    /// else are false alarms: explained when the step says why that code is fine, and only lightly penalised.
    /// Passing takes a verdict that fits and every blocking issue (without one: half of the should-fix issues); the score says how complete the review was.
    /// </summary>
    public static Result Grade(Exercise ex, IReadOnlyList<Comment>? comments, string? verdict)
    {
        comments ??= [];
        var by = ex.Issues.ToDictionary(i => i.Id, _ => new List<int>());
        var catOk = ex.Issues.ToDictionary(i => i.Id, _ => false);
        var outs = new List<CommentOut>();

        void Hit(Issue issue, int index, Comment c)
        {
            by[issue.Id].Add(index);
            if (c.Category == issue.Category || issue.Accept.Contains(c.Category ?? "")) catOk[issue.Id] = true;
        }

        for (var i = 0; i < comments.Count; i++)
        {
            var c = comments[i];
            if (c.File is not { Length: > 0 })
            {
                var general = ex.Issues.Where(x => x.At is null && (x.Category == c.Category || x.Accept.Contains(c.Category ?? ""))).ToList();
                foreach (var g in general) Hit(g, i, c);
                outs.Add(general.Count > 0 ? new(i, "hit", general[0].Id, null) : new(i, "general", null, null));
                continue;
            }
            if (ex.Files.FirstOrDefault(f => f.Path == c.File) is not { } file || RowsOf(c, file) is not { } rows)
            {
                outs.Add(new(i, "invalid", null, "This comment is not on a line of the diff."));
                continue;
            }
            var near = ex.Issues.SelectMany(issue => Anchors(issue).Where(a => a.File == file.Path).Select(a => (issue, gap: Gap(rows, a))))
                .Where(x => x.gap <= Tolerance).ToList();
            var exact = near.Where(x => x.gap == 0).Select(x => x.issue).Distinct().ToList();
            if (exact.Count > 0)
            {
                foreach (var issue in exact) Hit(issue, i, c);
                outs.Add(new(i, "hit", exact[0].Id, null));
            }
            else if (ex.Fine.FirstOrDefault(f => f.At.File == file.Path && Gap(rows, f.At) == 0) is { } fine)
                outs.Add(new(i, "fine", null, fine.Why));
            else if (near.Count > 0)
            {
                var closest = near.Min(x => x.gap);
                var issues = near.Where(x => x.gap == closest).Select(x => x.issue).Distinct().ToList();
                foreach (var issue in issues) Hit(issue, i, c);
                outs.Add(new(i, "hit", issues[0].Id, null));
            }
            else outs.Add(new(i, "extra", null, null));
        }

        bool Found(Issue i) => by[i.Id].Count > 0;
        var total = ex.Issues.Count;
        var found = ex.Issues.Count(Found);
        var blockingTotal = ex.Issues.Count(i => i.Severity == "blocking");
        var blockingFound = ex.Issues.Count(i => i.Severity == "blocking" && Found(i));
        // A comment filed as a nit is an offer, not a demand: it never counts against the learner.
        var falseAlarms = outs.Count(o => o.Outcome is "fine" or "extra" && comments[o.Index].Category != "readability");

        var serious = ex.Issues.Where(i => i.Severity != "nit").ToList();
        var hasBlocking = blockingTotal > 0;
        var verdictOk = verdict is not null && ex.Accepted.Contains(verdict);
        var verdictNote = VerdictNote(ex, verdict, verdictOk, hasBlocking, serious.Count > 0);

        double Credit(Issue i) => Found(i) ? Weight(i.Severity) * (catOk[i.Id] ? 1 : 0.85) : 0;
        double issuePart, verdictPart;
        bool passed;
        if (serious.Count > 0)
        {
            issuePart = 70 * ex.Issues.Sum(Credit) / ex.Issues.Sum(i => Weight(i.Severity)) - Math.Min(15, 5 * Math.Max(0, falseAlarms - 1));
            // Not approving a pull request that must be blocked is half right; blocking one that only needs comments is too.
            verdictPart = verdictOk ? 30 : (hasBlocking && verdict == "comment") || (!hasBlocking && verdict == "request-changes") ? 12 : 0;
            var seriousFound = serious.Where(Found).Sum(i => Weight(i.Severity));
            passed = verdictOk && (hasBlocking ? blockingFound == blockingTotal : seriousFound * 2 >= serious.Sum(i => Weight(i.Severity)));
        }
        else
        {
            // Nothing serious to find: the skill is restraint. Nits found are a small bonus, demands on fine code cost.
            var nitShare = total == 0 ? 1 : ex.Issues.Sum(Credit) / ex.Issues.Sum(i => Weight(i.Severity));
            issuePart = (total == 0 ? 70 : 55 + 15 * nitShare) - 15 * falseAlarms;
            verdictPart = verdictOk ? 30 : 0;
            passed = verdictOk && falseAlarms <= 1;
        }
        var score = (int)Math.Round(Math.Clamp(Math.Max(0, issuePart) + verdictPart, 0, 100));
        var stars = !passed ? 0 : score >= 90 ? 3 : score >= 70 ? 2 : 1;

        var missing = ex.Issues.Where(i => !Found(i)).GroupBy(i => i.At?.File).Select(g => new MissingOut(g.Key, g.Count())).ToList();
        var summary = total == 0
            ? (falseAlarms == 0 ? "Nothing here needed flagging, and you flagged nothing." : $"Nothing here needed flagging; you raised {Count(falseAlarms, "concern")} on code that is fine.")
            : $"You caught {found} of {Count(total, "issue")}{(blockingTotal > 0 ? $" ({blockingFound} of {blockingTotal} blocking)" : "")}"
              + (falseAlarms > 0 ? $", with {Count(falseAlarms, "false alarm")}" : "") + ".";

        return new(passed, score, stars, found, total, blockingFound, blockingTotal, falseAlarms,
            new(verdict, verdictOk, ex.Accepted, verdictNote), outs, missing, summary)
        {
            Full = true,
            Clean = ex.Clean,
            Issues = ex.Issues.Select(i => new IssueOut(i.Id, i.At?.File, i.At?.Side, i.At?.Start ?? 0, i.At?.End ?? 0, i.Category, i.Severity, i.Title, i.Why,
                i.Suggestion, i.Original, Found(i), catOk[i.Id], by[i.Id])).ToList(),
            Fine = ex.Fine.Select(f => new FineOut(f.At.File, f.At.Side, f.At.Start, f.At.End, f.Why)).ToList(),
        };
    }

    static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";

    static string VerdictNote(Exercise ex, string? verdict, bool ok, bool hasBlocking, bool hasSerious)
    {
        if (verdict is null) return "Pick a verdict: Approve, Comment or Request changes.";
        if (hasBlocking) return verdict switch
        {
            "request-changes" => "Right call. Something here must not merge as it is, and Request changes is how a reviewer says so.",
            "comment" => "Comment leaves the merge button open. When something must not ship as it is, say so with Request changes, so it cannot be merged by accident.",
            _ => "Approving this ships a problem that must be fixed first. An approval means \"I would be happy to be paged for this\".",
        };
        if (hasSerious) return verdict switch
        {
            "request-changes" => "Nothing here has to stop the merge. Request changes is for problems that must not ship; here Comment (or Approve with comments) is enough, and the author follows up.",
            _ when ok => "Fits. Nothing here must stop the merge, but the author should answer your comments before or right after it.",
            "approve" => "Approving skips the conversation this pull request needs. Leave it as Comment until the author has answered.",
            _ => "Nothing here needs another round. Approve with comments and let the author decide.",
        };
        return verdict switch
        {
            "approve" => ex.Issues.Count == 0
                ? "Right call. This pull request is ready, and approving good work quickly is part of the job."
                : "Right call. Nothing here is worth holding the merge for: leave the nits as optional and approve.",
            "comment" => "Nothing here needs an answer before merging. Withholding the approval makes the author wait for no reason: approve, and mark anything optional as a nit.",
            _ => "This pull request is fine. Blocking it over taste costs the author a day and teaches people to stop asking you for reviews.",
        };
    }

    /// <summary>The same result without the answer key, for an attempt that did not pass: the learner tries again.</summary>
    public static Result Redact(Result r) => r with
    {
        Full = false, Clean = null, Issues = [], Fine = [],
        Verdict = r.Verdict with { Accepted = [] },
        Comments = r.Comments.Select(c => c with { Issue = null }).ToList(),
    };

    // ------------------------------------------------------------------------------------------------ what the page gets

    static JsonArray FilesJson(List<DiffFile> files) => new(files.Select(f => (JsonNode)new JsonObject
    {
        ["path"] = f.Path, ["oldPath"] = f.OldPath, ["status"] = f.Status, ["lang"] = f.Lang, ["additions"] = f.Additions, ["deletions"] = f.Deletions,
        ["hunks"] = new JsonArray(f.Hunks.Select(h => (JsonNode)new JsonObject
        {
            ["header"] = Header(h), ["section"] = h.Section,
            ["rows"] = new JsonArray(h.Rows.Select(r => (JsonNode)new JsonObject { ["kind"] = r.Kind, ["old"] = r.Old, ["new"] = r.New, ["text"] = r.Text, ["index"] = r.Index }).ToArray()),
        }).ToArray()),
    }).ToArray());

    /// <summary>
    /// The lesson as the page gets it: a review step carries its parsed diffs and loses its issues, fine spots and verdict;
    /// a learn card's "prdiff" carries its parsed diffs and its notes resolved to lines.
    /// </summary>
    public static JsonObject ForLearner(JsonObject lesson)
    {
        foreach (var step in (lesson["steps"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if ((string?)step["type"] == "review") StepForLearner(step);
            else if (step["prdiff"] is JsonObject card) CardForLearner(card);
        }
        return lesson;
    }

    public static JsonObject StepForLearner(JsonObject step)
    {
        var problems = new List<string>();
        var files = Files(step["files"], problems);
        foreach (var k in new[] { "issues", "fine", "verdict", "clean" }) step.Remove(k);
        step["files"] = FilesJson(files);
        if (problems.Count > 0) step["problems"] = new JsonArray(problems.Select(p => (JsonNode)p).ToArray());
        return step;
    }

    static void CardForLearner(JsonObject card)
    {
        var problems = new List<string>();
        var files = Files(card["files"], problems);
        card["files"] = FilesJson(files);
        foreach (var note in (card["notes"] as JsonArray ?? []).OfType<JsonObject>())
            if (Resolve(note, files, "note", problems) is { } at)
                note["at"] = new JsonObject { ["file"] = at.File, ["side"] = at.Side, ["start"] = at.Start, ["end"] = at.End, ["first"] = at.First, ["last"] = at.Last };
        if (problems.Count > 0) card["problems"] = new JsonArray(problems.Select(p => (JsonNode)p).ToArray());
    }

    // ------------------------------------------------------------------------------------------------ dojo validate

    /// <summary>
    /// Checks one review step: the pull request reads like one, every diff parses, every issue and fine spot points at a
    /// line that exists, categories and severities are known, the verdict agrees with the severities. Then it proves the
    /// grader on it: a review that comments on every issue passes with full marks, and approving without a word fails.
    /// </summary>
    public static List<(bool Error, string Message)> Validate(JsonObject step, HashSet<string>? ids = null)
    {
        var issues = new List<(bool, string)>();
        if (Str(step["title"]) is not { Length: > 0 }) issues.Add((true, "missing 'title'"));
        if (Str(step["prompt"]) is not { Length: > 0 }) issues.Add((true, "missing 'prompt' (what the learner is asked to do, in a sentence or two)"));
        if (step["pr"] is not JsonObject pr) issues.Add((true, "needs \"pr\": { \"title\", \"author\", \"body\", and optionally \"number\", \"branch\", \"base\", \"ticket\", \"checks\" }"));
        else
        {
            foreach (var k in new[] { "title", "author" }) if (Str(pr[k]) is not { Length: > 0 }) issues.Add((true, $"pr needs \"{k}\""));
            if (Text(pr["body"]) is not { Length: > 0 }) issues.Add((true, "pr needs a \"body\" (the description; a deliberately poor one is still a description)"));
            foreach (var c in (pr["checks"] as JsonArray ?? []))
                if (c is not JsonObject co || Str(co["name"]) is null || Str(co["status"]) is not ("pass" or "fail" or "pending" or "skipped"))
                    issues.Add((true, "pr \"checks\" entries are { \"name\", \"status\": pass | fail | pending | skipped }"));
        }
        var (ex, problems) = Load(step);
        issues.AddRange(problems.Select(p => (true, p)));
        if (ex is null) return issues;
        if (ids is not null && ex.Id.Length > 0 && !ids.Add(ex.Id)) issues.Add((true, $"the id \"{ex.Id}\" is used by another review exercise"));
        if (problems.Count > 0) return issues;

        var changed = ex.Files.Sum(f => f.Additions + f.Deletions);
        if (changed < 8) issues.Add((false, $"only {changed} changed lines: a review exercise should read like a real pull request"));
        if (changed > 420) issues.Add((false, $"{changed} changed lines is a lot to review on one page; split it or trim the diff"));
        if (!ex.Clean && ex.Fine.Count == 0) issues.Add((false, "no \"fine\" spots: add one or two places that look suspicious but are OK, with the reason"));
        foreach (var group in ex.Issues.Where(i => i.At is not null).GroupBy(i => (i.At!.File, i.At.First)).Where(g => g.Count() > 1))
            issues.Add((true, $"issues {string.Join(" and ", group.Select(i => $"\"{i.Id}\""))} start on the same line; merge them or anchor them apart"));
        foreach (var i in ex.Issues.Where(i => i.At is null && i.Also.Count == 0 && ex.Issues.Any(o => o != i && o.At is null && o.Category == i.Category)))
            issues.Add((true, $"issue \"{i.Id}\": two whole-PR issues share the category {i.Category}, so one comment would count for both"));

        // The reference review: one comment per issue, on its line, in its category, and the first accepted verdict.
        var perfect = ex.Issues.Select(i => i.At is { } at
            ? new Comment(at.File, at.Start, at.Side, at.End == at.Start ? null : at.End, at.Side, i.Category, "reference")
            : new Comment(null, Category: i.Category, Text: "reference")).ToList();
        var best = Grade(ex, perfect, ex.Accepted[0]);
        if (!best.Passed || best.Score != 100 || best.Found != best.Total)
            issues.Add((true, $"the reference review (a comment on every issue) scores {best.Score} and {(best.Passed ? "passes" : "does not pass")}: {best.Summary} Are two issues or an issue and a fine spot too close together?"));
        foreach (var i in best.Issues.Where(i => i.By.Count != 1))
            issues.Add((true, $"issue \"{i.Id}\" is matched by {i.By.Count} of the reference comments: its lines overlap another issue's"));
        if (!ex.Clean && ex.Issues.Any(i => i.Severity != "nit") && Grade(ex, [], "approve").Passed)
            issues.Add((true, "approving without a comment passes: the issues or the verdict are wrong"));
        if (Grade(ex, [], ex.Accepted.Contains("approve") ? "request-changes" : "approve").Passed)
            issues.Add((true, "the opposite verdict passes too"));
        return issues;
    }

    /// <summary>Checks a learn card's "prdiff": the diffs parse and every note points at a line.</summary>
    public static List<string> CheckCard(JsonObject step)
    {
        var problems = new List<string>();
        if (step["prdiff"] is not { } node) return problems;
        if ((string?)step["type"] != "learn") problems.Add("\"prdiff\" only works on learn cards");
        if (node is not JsonObject card) { problems.Add("\"prdiff\" must be an object"); return problems; }
        var inner = new List<string>();
        var files = Files(card["files"], inner);
        foreach (var (note, n) in (card["notes"] as JsonArray ?? []).Select((x, i) => (x, i + 1)))
        {
            if (note is not JsonObject o) { inner.Add($"note {n} is not an object"); continue; }
            if (Text(o["text"]) is not { Length: > 0 }) inner.Add($"note {n}: needs \"text\"");
            if (Str(o["kind"]) is { } kind && kind is not ("good" or "bad" or "info")) inner.Add($"note {n}: \"kind\" is good, bad or info");
            if (Str(o["category"]) is { } cat && !Categories.Contains(cat)) inner.Add($"note {n}: \"category\" must be one of {string.Join(", ", Categories)}");
            if (Str(o["severity"]) is { } sev && !Severities.Contains(sev)) inner.Add($"note {n}: \"severity\" must be one of {string.Join(", ", Severities)}");
            if (files.Count > 0) Resolve(o, files, $"note {n}", inner);
        }
        problems.AddRange(inner.Select(p => "prdiff: " + p));
        return problems;
    }

    // ------------------------------------------------------------------------------------------------ the review lab

    sealed record Entry(string Id, string Track, string Module, string Lesson, int Step, JsonObject Summary);
    static readonly Lock Gate = new();
    static (DateTime At, string Root, List<Entry> List)? _index;

    /// <summary>Every review step in the content, in teaching order. Rebuilt at most every 20 seconds, so edits show up without a restart.</summary>
    static List<Entry> Index(Content content)
    {
        lock (Gate)
        {
            if (_index is { } cached && cached.Root == content.TracksDir && DateTime.UtcNow - cached.At < TimeSpan.FromSeconds(20)) return cached.List;
            var list = new List<Entry>();
            var seen = new HashSet<string>();
            foreach (var track in content.Tracks().OfType<JsonObject>())
            foreach (var module in (track["modules"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var meta in (module["lessons"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var (t, m, l) = ((string)track["id"]!, (string)module["id"]!, (string)meta["id"]!);
                // Reading every lesson of every topic is slow; a review step is only looked for where the file mentions one.
                var file = Path.Combine(content.TracksDir, t, m, l + ".json");
                try { if (!File.ReadAllText(file).Contains("\"review\"")) continue; } catch (IOException) { continue; }
                JsonObject? lesson;
                try { lesson = content.Lesson(t, m, l); } catch (Exception e) when (e is JsonException or InvalidDataException or IOException) { continue; }
                var steps = lesson?["steps"] as JsonArray ?? [];
                for (var i = 0; i < steps.Count; i++)
                {
                    if (steps[i] is not JsonObject step || (string?)step["type"] != "review" || Str(step["id"]) is not { Length: > 0 } id || !seen.Add(id)) continue;
                    var files = Files(step["files"], []);
                    var pr = step["pr"] as JsonObject;
                    list.Add(new(id, t, m, l, i, new JsonObject
                    {
                        ["id"] = id, ["title"] = Str(step["title"]), ["track"] = t, ["module"] = m, ["lesson"] = l, ["step"] = i,
                        ["trackTitle"] = Str(track["title"]), ["moduleTitle"] = Str(module["title"]), ["lessonTitle"] = Str(lesson?["title"]),
                        ["project"] = Str(module["kind"]) == "project",
                        ["prTitle"] = Str(pr?["title"]), ["number"] = pr?["number"]?.DeepClone(), ["author"] = Str(pr?["author"]),
                        ["files"] = files.Count, ["additions"] = files.Sum(f => f.Additions), ["deletions"] = files.Sum(f => f.Deletions),
                        ["langs"] = new JsonArray(files.Select(f => f.Lang).Where(x => x != "plain").Distinct().Select(x => (JsonNode)x).ToArray()),
                    }));
                }
            }
            _index = (DateTime.UtcNow, content.TracksDir, list);
            return list;
        }
    }

    public record CheckRequest(string? Track, string? Module, string? Lesson, int? Step, string? Id, List<Comment>? Comments, string? Verdict, bool Reveal = false);

    public static void Map(WebApplication app, Content content, JsonSerializerOptions json)
    {
        // The lab's list: every review exercise, wherever a lesson holds it.
        app.MapGet("/api/review/list", () => Results.Text(new JsonObject
        {
            ["exercises"] = new JsonArray(Index(content).Select(e => e.Summary.DeepClone()).ToArray()),
        }.ToJsonString(), "application/json"));

        // One exercise by id, as the learner sees it (no issues), with its neighbours in the list.
        app.MapGet("/api/review/exercise/{id}", (string id) =>
        {
            var index = Index(content);
            var at = index.FindIndex(e => e.Id == id);
            if (at < 0) return Results.NotFound();
            var e = index[at];
            if ((content.Lesson(e.Track, e.Module, e.Lesson)?["steps"] as JsonArray)?.ElementAtOrDefault(e.Step) is not JsonObject step) return Results.NotFound();
            step.Parent?.AsArray().Remove(step);
            return Results.Text(new JsonObject
            {
                ["step"] = StepForLearner(step), ["info"] = e.Summary.DeepClone(),
                ["prev"] = at > 0 ? index[at - 1].Id : null, ["next"] = at + 1 < index.Count ? index[at + 1].Id : null,
            }.ToJsonString(), "application/json");
        });

        // Grade a review. The step is looked up here, so the issues never have to be in the page. An attempt that does not
        // pass gets its result without the answer key, unless the page asks for it ("reveal": the lab, or Show answer).
        app.MapPost("/api/review/check", (CheckRequest req) =>
        {
            var (t, m, l, idx) = (req.Track, req.Module, req.Lesson, req.Step ?? -1);
            if (req.Id is { Length: > 0 } id)
            {
                if (Index(content).FirstOrDefault(e => e.Id == id) is not { } e) return Results.NotFound();
                (t, m, l, idx) = (e.Track, e.Module, e.Lesson, e.Step);
            }
            if (t is null || m is null || l is null) return Results.NotFound();
            if ((content.Lesson(t, m, l)?["steps"] as JsonArray)?.ElementAtOrDefault(idx) is not JsonObject step || (string?)step["type"] != "review")
                return Results.NotFound();
            if (Load(step).Exercise is not { } ex) return Results.Problem("This review exercise is broken: run dojo validate.");
            if ((req.Comments?.Count ?? 0) > 200) return Results.BadRequest("too many comments");
            var result = Grade(ex, req.Comments, Verdicts.Contains(req.Verdict) ? req.Verdict : null);
            return Results.Json(result.Passed || req.Reveal ? result : Redact(result), json);
        });
    }
}
