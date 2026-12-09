using System.Text.Json.Nodes;
using CodeDojo;

namespace CodeDojo.Tests;

/// <summary>Code review practice (ReviewSteps.cs): the unified diff parser, anchors, grading and what `dojo validate` catches.</summary>
public class ReviewStepsTests
{
    static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    // ------------------------------------------------------------------ the diff parser

    [Fact]
    public void ParseDiff_numbers_both_sides_and_counts_the_hunk()
    {
        var hunks = ReviewSteps.ParseDiff([
            "@@ -10 +10 @@ class Basket",
            " var total = 0m;",
            "-foreach (var i in items) total += i.Price;",
            "+foreach (var i in items)",
            "+    total += i.Price * i.Quantity;",
            " return total;",
        ]);
        var h = Assert.Single(hunks);
        Assert.Equal((10, 3, 10, 4), (h.OldStart, h.OldCount, h.NewStart, h.NewCount));
        Assert.Equal("class Basket", h.Section);
        Assert.Equal("@@ -10,3 +10,4 @@ class Basket", ReviewSteps.Header(h));
        Assert.Equal(["ctx", "del", "add", "add", "ctx"], h.Rows.Select(r => r.Kind));
        Assert.Equal([10, 11, null, null, 12], h.Rows.Select(r => r.Old));
        Assert.Equal([10, null, 11, 12, 13], h.Rows.Select(r => r.New));
        Assert.Equal("    total += i.Price * i.Quantity;", h.Rows[3].Text);
    }

    [Fact]
    public void ParseDiff_accepts_a_real_git_diff_with_headers_counts_and_no_newline_marker()
    {
        var hunks = ReviewSteps.ParseDiff("""
            diff --git a/src/A.cs b/src/A.cs
            index 83db48f..bf2a1c9 100644
            --- a/src/A.cs
            +++ b/src/A.cs
            @@ -1,3 +1,4 @@
             using System;
            +using System.Linq;

             namespace A;
            @@ -20,2 +21,2 @@ void Run()
            -    Old();
            +    New();
             }
            \ No newline at end of file
            """.Replace("\r\n", "\n").Split('\n'));
        Assert.Equal(2, hunks.Count);
        Assert.Equal("", hunks[0].Rows[2].Text);          // an empty line inside a hunk is an empty context line
        Assert.Equal("ctx", hunks[0].Rows[2].Kind);
        Assert.Equal(21, hunks[1].Rows[1].New);
        Assert.Equal(20, hunks[1].Rows[0].Old);
        Assert.True(hunks[1].Rows[0].Index - hunks[0].Rows[^1].Index > 100);   // rows of different hunks are never near each other
    }

    [Fact]
    public void ParseDiff_handles_new_and_deleted_files()
    {
        var added = Assert.Single(ReviewSteps.ParseDiff(["@@ -0,0 +1,2 @@", "+a", "+b"]));
        Assert.Equal((0, 0, 1, 2), (added.OldStart, added.OldCount, added.NewStart, added.NewCount));
        Assert.Equal([1, 2], added.Rows.Select(r => r.New));
        var deleted = Assert.Single(ReviewSteps.ParseDiff(["@@ -1 +0,0 @@", "-a", "-b"]));
        Assert.Equal([1, 2], deleted.Rows.Select(r => r.Old));
        Assert.Equal(0, deleted.NewCount);
    }

    [Theory]
    [InlineData("@@ -1,5 +1,2 @@| a|+b", "the header says 5 old lines, the body has 1")]
    [InlineData("@@ -1 +1 @@| a|+b|@@ -9 +9 @@| c|-d", "the new start should be 10")]
    [InlineData("@@ -5 +5 @@| a|+b|@@ -3 +4 @@| c|-d", "overlaps")]
    [InlineData("@@ -1 +1 @@| a| b", "changes nothing")]
    [InlineData("@@ -1 +1 @@| a|*b", "starts with a space, + or -")]
    [InlineData(" a|+b", "expected a hunk header")]
    [InlineData("@@ -1 +1 @@| a|@@ nonsense", "not a valid hunk header")]
    [InlineData("", "no hunks")]
    public void ParseDiff_rejects_diffs_a_real_tool_would_not_produce(string diff, string expected)
    {
        var e = Assert.Throws<FormatException>(() => ReviewSteps.ParseDiff(diff.Split('|')));
        Assert.Contains(expected, e.Message);
    }

    // ------------------------------------------------------------------ a small exercise

    /// <summary>Two files. Issues: a blocking bug (line 12 of Basket.cs), a should-fix on a removed line, a nit, and "no tests" on the whole PR.</summary>
    const string Sample = """
        { "type": "review", "id": "sample-basket", "title": "Basket totals", "prompt": "Review it.",
          "pr": { "title": "Basket: quantity", "author": "Noor Haddad", "body": "Adds quantity." },
          "files": [
            { "path": "src/Basket.cs", "diff": [
              "@@ -8 +8 @@ public class Basket",
              "     public decimal Total(IReadOnlyList<Item> items)",
              "     {",
              "-        if (items is null) throw new ArgumentNullException(nameof(items));",
              "         var total = 0m;",
              "-        for (var i = 0; i < items.Count; i++)",
              "+        for (var i = 0; i <= items.Count; i++)",
              "+            total += items[i].Price * items[i].Quantity;",
              "-            total += items[i].Price;",
              "         return total;",
              "     }",
              "@@ -40 +39 @@ public class Basket",
              "     public int Count => _items.Count;",
              "+    public bool flag_empty => _items.Count == 0;",
              "+    public void Clear() => _items.Clear();",
              " }"
            ] },
            { "path": "src/Item.cs", "status": "added", "diff": [ "@@ -0,0 +1 @@", "+namespace Shop;", "+", "+public record Item(string Name, decimal Price, int Quantity);" ] }
          ],
          "issues": [
            { "id": "off-by-one", "file": "src/Basket.cs", "match": "i <= items.Count", "lines": 2, "category": "bug", "severity": "blocking",
              "title": "Reads one past the end", "why": "The last index is Count - 1.", "suggestion": ["        for (var i = 0; i < items.Count; i++)", "            total += items[i].Price * items[i].Quantity;"] },
            { "id": "null-guard", "file": "src/Basket.cs", "side": "old", "match": "ArgumentNullException", "category": "bug", "accept": ["design"], "severity": "should-fix",
              "title": "The null check went away", "why": "Callers now get a NullReferenceException." },
            { "id": "naming", "file": "src/Basket.cs", "match": "flag_empty", "category": "readability", "severity": "nit", "title": "nit: IsEmpty", "why": "PascalCase." },
            { "id": "no-tests", "category": "tests", "severity": "should-fix", "title": "No tests", "why": "Quantity is untested." }
          ],
          "fine": [ { "file": "src/Item.cs", "match": "public record Item", "why": "A positional record is the right shape for a value like this." } ]
        }
        """;

    static ReviewSteps.Exercise Exercise(string json = Sample)
    {
        var (ex, problems) = ReviewSteps.Load(Json(json));
        Assert.Empty(problems);
        return ex!;
    }

    static ReviewSteps.Comment On(string file, int line, string category, string side = "new", int? end = null) => new(file, line, side, end, null, category, "a comment");

    [Fact]
    public void Load_resolves_anchors_by_text_to_lines_and_rows()
    {
        var ex = Exercise();
        var bug = ex.Issues.Single(i => i.Id == "off-by-one");
        Assert.Equal(("src/Basket.cs", "new", 11, 12), (bug.At!.File, bug.At.Side, bug.At.Start, bug.At.End));
        Assert.Equal(["        for (var i = 0; i <= items.Count; i++)", "            total += items[i].Price * items[i].Quantity;"], bug.Original);
        var guard = ex.Issues.Single(i => i.Id == "null-guard");
        Assert.Equal(("old", 10), (guard.At!.Side, guard.At.Start));
        Assert.Null(ex.Issues.Single(i => i.Id == "no-tests").At);
        Assert.Equal(["request-changes"], ex.Accepted);
        Assert.Equal(3, ex.Files[1].Additions);
        Assert.Equal("csharp", ex.Files[0].Lang);
    }

    [Fact]
    public void A_review_that_finds_everything_scores_full_marks()
    {
        var r = ReviewSteps.Grade(Exercise(), [
            On("src/Basket.cs", 11, "bug"), On("src/Basket.cs", 10, "design", side: "old"), On("src/Basket.cs", 40, "readability"), new(null, Category: "tests", Text: "tests?"),
        ], "request-changes");
        Assert.True(r.Passed);
        Assert.Equal((100, 3, 4, 4, 0), (r.Score, r.Stars, r.Found, r.Total, r.FalseAlarms));
        Assert.All(r.Issues, i => Assert.True(i.Found && i.CategoryOk));
        Assert.All(r.Comments, c => Assert.Equal("hit", c.Outcome));
        Assert.True(r.Verdict.Ok);
    }

    [Fact]
    public void Line_proximity_is_forgiving_and_the_category_does_not_have_to_agree()
    {
        // Two rows below the bug's last line (the "return total;" line), filed as performance.
        var r = ReviewSteps.Grade(Exercise(), [On("src/Basket.cs", 13, "performance")], "request-changes");
        var bug = r.Issues.Single(i => i.Id == "off-by-one");
        Assert.True(bug.Found);
        Assert.False(bug.CategoryOk);
        Assert.Equal([0], bug.By);
        Assert.True(r.Passed);                 // the blocking issue is found and the verdict fits
        Assert.InRange(r.Score, 40, 69);       // but most of the review is missing
        Assert.Equal(1, r.Stars);
    }

    [Fact]
    public void A_range_comment_counts_for_every_issue_it_covers_and_a_far_comment_for_none()
    {
        var ex = Exercise();
        var range = ReviewSteps.Grade(ex, [On("src/Basket.cs", 9, "bug", end: 12)], "request-changes");   // covers the removed guard and the loop
        Assert.True(range.Issues.Single(i => i.Id == "off-by-one").Found);
        Assert.True(range.Issues.Single(i => i.Id == "null-guard").Found);
        var far = ReviewSteps.Grade(ex, [On("src/Basket.cs", 41, "bug")], "request-changes");               // Clear(): next to the nit
        Assert.Equal("hit", far.Comments[0].Outcome);                                                         // one row from the nit
        Assert.False(far.Issues.Single(i => i.Id == "off-by-one").Found);
        Assert.False(far.Passed);
        var otherHunk = ReviewSteps.Grade(ex, [On("src/Basket.cs", 14, "bug")], "request-changes");          // "}" three rows below the bug
        Assert.Equal("extra", otherHunk.Comments[0].Outcome);
    }

    [Fact]
    public void Approving_a_blocking_bug_fails_whatever_was_found()
    {
        var all = new[] { On("src/Basket.cs", 11, "bug"), On("src/Basket.cs", 10, "bug", side: "old"), On("src/Basket.cs", 40, "readability"), new(null, Category: "tests") };
        var approve = ReviewSteps.Grade(Exercise(), all, "approve");
        Assert.False(approve.Passed);
        Assert.False(approve.Verdict.Ok);
        Assert.Equal(70, approve.Score);
        Assert.Contains("ships a problem", approve.Verdict.Note);
        var comment = ReviewSteps.Grade(Exercise(), all, "comment");
        Assert.False(comment.Passed);
        Assert.Equal(82, comment.Score);       // not approving is half right
        Assert.False(ReviewSteps.Grade(Exercise(), all, null).Passed);
    }

    [Fact]
    public void Missing_the_blocking_issue_fails_even_with_the_right_verdict()
    {
        var r = ReviewSteps.Grade(Exercise(), [On("src/Basket.cs", 10, "bug", side: "old"), On("src/Basket.cs", 40, "readability"), new(null, Category: "tests")], "request-changes");
        Assert.False(r.Passed);
        Assert.Equal((0, 1), (r.BlockingFound, r.BlockingTotal));
        Assert.Equal("src/Basket.cs", Assert.Single(r.Missing).File);
    }

    [Fact]
    public void False_alarms_are_explained_and_cost_little()
    {
        var found = new[] { On("src/Basket.cs", 11, "bug"), On("src/Basket.cs", 10, "bug", side: "old"), On("src/Basket.cs", 40, "readability"), new ReviewSteps.Comment(null, Category: "tests") };
        var one = ReviewSteps.Grade(Exercise(), [.. found, On("src/Item.cs", 3, "design")], "request-changes");
        Assert.Equal("fine", one.Comments[4].Outcome);
        Assert.Contains("positional record", one.Comments[4].Note);
        Assert.Equal((100, 1), (one.Score, one.FalseAlarms));                 // the first one is free
        var three = ReviewSteps.Grade(Exercise(), [.. found, On("src/Item.cs", 3, "design"), On("src/Item.cs", 1, "design"), On("src/Item.cs", 2, "bug")], "request-changes");
        Assert.Equal((90, 3), (three.Score, three.FalseAlarms));
        Assert.True(three.Passed);
        var nits = ReviewSteps.Grade(Exercise(), [.. found, On("src/Item.cs", 3, "readability"), On("src/Item.cs", 1, "readability"), On("src/Item.cs", 2, "readability")], "request-changes");
        Assert.Equal((100, 0), (nits.Score, nits.FalseAlarms));               // nits are offers, not demands
        var invalid = ReviewSteps.Grade(Exercise(), [On("src/Basket.cs", 999, "bug"), On("src/Nope.cs", 1, "bug")], "request-changes");
        Assert.All(invalid.Comments, c => Assert.Equal("invalid", c.Outcome));
        Assert.Equal(0, invalid.FalseAlarms);
    }

    [Fact]
    public void A_general_comment_matches_a_whole_pr_issue_by_category_only()
    {
        var hit = ReviewSteps.Grade(Exercise(), [new(null, Category: "tests")], "request-changes");
        Assert.True(hit.Issues.Single(i => i.Id == "no-tests").Found);
        var miss = ReviewSteps.Grade(Exercise(), [new(null, Category: "design")], "request-changes");
        Assert.False(miss.Issues.Single(i => i.Id == "no-tests").Found);
        Assert.Equal("general", miss.Comments[0].Outcome);
        Assert.Equal(0, miss.FalseAlarms);
    }

    const string Clean = """
        { "type": "review", "id": "sample-clean", "title": "A tidy fix", "prompt": "Review it.", "clean": true,
          "pr": { "title": "Fix typo in log message", "author": "Tomás Ferreira", "body": "Fixes a typo." },
          "files": [ { "path": "src/Log.cs", "diff": ["@@ -3 +3 @@", " void Run()", " {", "-    Log(\"Strating\");", "+    Log(\"Starting\");", "     var retries = 3;", " }"] } ],
          "fine": [ { "file": "src/Log.cs", "match": "var retries = 3;", "why": "An unchanged line: not this pull request's business." } ] }
        """;

    [Fact]
    public void A_clean_pull_request_wants_an_approval_and_restraint()
    {
        var ex = Exercise(Clean);
        Assert.True(ex.Clean);
        Assert.Equal(["approve"], ex.Accepted);
        var approve = ReviewSteps.Grade(ex, [], "approve");
        Assert.Equal((true, 100, 3), (approve.Passed, approve.Score, approve.Stars));
        var blocked = ReviewSteps.Grade(ex, [On("src/Log.cs", 5, "design")], "request-changes");
        Assert.False(blocked.Passed);
        Assert.Contains("fine", blocked.Verdict.Note);
        Assert.False(ReviewSteps.Grade(ex, [], "comment").Passed);
        var nit = ReviewSteps.Grade(ex, [On("src/Log.cs", 5, "readability")], "approve");
        Assert.Equal((true, 100), (nit.Passed, nit.Score));
        var picky = ReviewSteps.Grade(ex, [On("src/Log.cs", 6, "design"), On("src/Log.cs", 4, "bug")], "approve");
        Assert.False(picky.Passed);                       // two demands on fine code
        Assert.Equal(70, picky.Score);
        Assert.Equal("fine", picky.Comments[0].Outcome);
    }

    [Fact]
    public void Should_fix_only_accepts_comment_or_approve_but_not_a_block()
    {
        var step = Json(Sample);
        var issues = step["issues"]!.AsArray();
        issues.RemoveAt(0);                               // no blocking issue left
        var (ex, problems) = ReviewSteps.Load(step);
        Assert.Empty(problems);
        Assert.Equal(["comment", "approve"], ex!.Accepted);
        var comments = new[] { On("src/Basket.cs", 10, "bug", side: "old"), new ReviewSteps.Comment(null, Category: "tests") };
        Assert.True(ReviewSteps.Grade(ex, comments, "comment").Passed);
        Assert.True(ReviewSteps.Grade(ex, comments, "approve").Passed);
        var block = ReviewSteps.Grade(ex, comments, "request-changes");
        Assert.False(block.Passed);
        Assert.Contains("Nothing here has to stop the merge", block.Verdict.Note);
    }

    [Fact]
    public void Redact_keeps_the_feedback_and_drops_the_answer_key()
    {
        var full = ReviewSteps.Grade(Exercise(), [On("src/Basket.cs", 11, "bug"), On("src/Item.cs", 3, "design")], "approve");
        Assert.True(full.Full);
        Assert.NotEmpty(full.Issues);
        var r = ReviewSteps.Redact(full);
        Assert.False(r.Full);
        Assert.Empty(r.Issues);
        Assert.Empty(r.Fine);
        Assert.Empty(r.Verdict.Accepted);
        Assert.Null(r.Clean);
        Assert.All(r.Comments, c => Assert.Null(c.Issue));
        Assert.Equal("hit", r.Comments[0].Outcome);       // which comments landed is still said
        Assert.Contains("positional record", r.Comments[1].Note);
        Assert.Equal((1, 4), (r.Found, r.Total));
        Assert.Equal(3, r.Missing.Sum(m => m.Count));     // two in Basket.cs, one on the whole pull request
    }

    // ------------------------------------------------------------------ what the page gets, and what validate catches

    [Fact]
    public void ForLearner_sends_parsed_diffs_and_no_answers()
    {
        var lesson = Json($$"""{ "steps": [ {{Sample}}, { "type": "learn", "body": "x", "prdiff": { "files": [ { "path": "a.py", "diff": ["@@ -1 +1 @@", " import os", "+import sys"] } ], "notes": [ { "file": "a.py", "match": "import sys", "text": "Unused." } ] } } ] }""");
        ReviewSteps.ForLearner(lesson);
        var step = lesson["steps"]![0]!.AsObject();
        Assert.Null(step["issues"]);
        Assert.Null(step["fine"]);
        Assert.Null(step["verdict"]);
        Assert.DoesNotContain("Reads one past the end", step.ToJsonString());
        var file = step["files"]![0]!;
        Assert.Equal("@@ -8,8 +8,7 @@ public class Basket", (string)file["hunks"]![0]!["header"]!);
        Assert.Equal(4, (int)file["additions"]!);
        Assert.Equal("del", (string)file["hunks"]![0]!["rows"]![2]!["kind"]!);
        var card = lesson["steps"]![1]!["prdiff"]!;
        Assert.Equal(2, (int)card["notes"]![0]!["at"]!["start"]!);
        Assert.Equal("python", (string)card["files"]![0]!["lang"]!);
    }

    [Fact]
    public void Validate_passes_the_samples()
    {
        Assert.DoesNotContain(ReviewSteps.Validate(Json(Sample)), i => i.Error);
        Assert.DoesNotContain(ReviewSteps.Validate(Json(Clean)), i => i.Error);
    }

    [Theory]
    [InlineData("\"match\": \"i <= items.Count\"", "\"match\": \"no such text\"", "no line on the new side")]
    [InlineData("\"match\": \"i <= items.Count\"", "\"match\": \"total\"", "make \"match\" longer")]
    [InlineData("\"side\": \"old\", \"match\": \"ArgumentNullException\"", "\"match\": \"ArgumentNullException\"", "no line on the new side")]
    [InlineData("\"category\": \"readability\"", "\"category\": \"style\"", "\"category\" must be one of")]
    [InlineData("\"severity\": \"nit\"", "\"severity\": \"minor\"", "\"severity\" must be one of")]
    [InlineData("\"id\": \"sample-basket\",", "\"id\": \"sample-basket\", \"verdict\": \"approve\",", "must be \"request-changes\"")]
    [InlineData("\"id\": \"sample-basket\",", "\"id\": \"Sample Basket\",", "needs an \"id\"")]
    [InlineData("\"@@ -40 +39 @@ public class Basket\"", "\"@@ -40 +41 @@ public class Basket\"", "the new start should be 39")]
    [InlineData("\"file\": \"src/Item.cs\", \"match\": \"public record Item\"", "\"file\": \"src/Basket.cs\", \"match\": \"flag_empty\"", "overlaps an issue")]
    [InlineData("\"match\": \"flag_empty\"", "\"match\": \"i <= items.Count\"", "start on the same line")]
    [InlineData("\"author\": \"Noor Haddad\",", "", "pr needs \"author\"")]
    public void Validate_catches_broken_exercises(string find, string replace, string expected)
    {
        Assert.Contains(find, Sample);
        var problems = ReviewSteps.Validate(Json(Sample.Replace(find, replace)));
        Assert.Contains(problems, p => p.Error && p.Message.Contains(expected));
    }

    [Fact]
    public void Validate_wants_issues_or_an_explicit_clean_flag_and_unique_ids()
    {
        var noFlag = Json(Clean);
        noFlag.Remove("clean");
        Assert.Contains(ReviewSteps.Validate(noFlag), p => p.Error && p.Message.Contains("\"clean\": true"));
        var both = Json(Sample);
        both["clean"] = true;
        Assert.Contains(ReviewSteps.Validate(both), p => p.Error && p.Message.Contains("nothing to flag"));
        var ids = new HashSet<string>();
        Assert.DoesNotContain(ReviewSteps.Validate(Json(Clean), ids), p => p.Error);
        Assert.Contains(ReviewSteps.Validate(Json(Clean), ids), p => p.Error && p.Message.Contains("used by another review exercise"));
    }

    [Fact]
    public void CheckCard_checks_a_learn_cards_annotated_diff()
    {
        var good = Json("""{ "type": "learn", "body": "x", "prdiff": { "files": [ { "path": "a.sql", "diff": ["@@ -1 +1 @@", " SELECT 1;", "+SELECT 2;"] } ], "notes": [ { "file": "a.sql", "match": "SELECT 2", "kind": "good", "text": "ok" } ] } }""");
        Assert.Empty(ReviewSteps.CheckCard(good));
        var bad = Json("""{ "type": "learn", "body": "x", "prdiff": { "files": [ { "path": "a.sql", "diff": ["@@ -1 +1 @@", " SELECT 1;", "+SELECT 2;"] } ], "notes": [ { "file": "a.sql", "match": "SELECT 3", "kind": "meh", "text": "ok" } ] } }""");
        var problems = ReviewSteps.CheckCard(bad);
        Assert.Contains(problems, p => p.Contains("no line on the new side"));
        Assert.Contains(problems, p => p.Contains("\"kind\" is good, bad or info"));
    }
}
