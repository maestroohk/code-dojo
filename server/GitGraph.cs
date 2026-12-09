using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CodeDojo;

/// <summary>
/// `dojo validate` for the Git topic's commit graphs (<c>"gitgraph"</c> on a learn card, drawn by ui/gitgraph.js): the
/// commits must form a real history (unique hex ids, parents that exist and come earlier, so no cycles), and every
/// frame may only point at commits that exist: branches, tags, HEAD, unreachable tips and bisect marks.
/// </summary>
public static partial class GitGraph
{
    static readonly HashSet<string> Marks = ["good", "bad", "test", "skip"];

    [GeneratedRegex("^[0-9a-f]{7,40}$")] private static partial Regex Hex();

    public static IEnumerable<string> Check(JsonObject step)
    {
        if (step["gitgraph"] is not { } node) yield break;
        if ((string?)step["type"] != "learn") yield return "\"gitgraph\" only works on learn cards";
        if (node is not JsonObject graph) { yield return "\"gitgraph\" must be an object"; yield break; }
        if (graph["commits"] is not JsonArray commits || commits.Count == 0) { yield return "gitgraph needs \"commits\" (oldest first)"; yield break; }
        var ids = new HashSet<string>();
        foreach (var c in commits)
        {
            if (c is not JsonObject commit || (string?)commit["id"] is not { } id) { yield return "gitgraph: every commit needs an \"id\""; continue; }
            if (!Hex().IsMatch(id)) yield return $"gitgraph: commit id \"{id}\" should look like a Git hash (7 to 40 hex digits)";
            if ((string?)commit["msg"] is not { Length: > 0 }) yield return $"gitgraph: commit {id} needs a \"msg\" (its subject line)";
            foreach (var p in commit["parents"] as JsonArray ?? [])
                if (!ids.Contains((string?)p ?? "")) yield return $"gitgraph: commit {id} has parent \"{p}\", which is not an earlier commit in the list (list them oldest first)";
            if ((string?)commit["from"] is { } from && !ids.Contains(from)) yield return $"gitgraph: commit {id} is a copy \"from\" {from}, which is not an earlier commit";
            if (!ids.Add(id)) yield return $"gitgraph: commit id {id} appears twice";
        }
        if (graph["frames"] is not JsonArray frames || frames.Count == 0) { yield return "gitgraph needs at least one frame"; yield break; }
        for (var i = 0; i < frames.Count; i++)
        {
            var name = $"gitgraph frame {i + 1}";
            if (frames[i] is not JsonObject frame) { yield return name + " must be an object"; continue; }
            var refs = frame["refs"] as JsonObject ?? [];
            if (refs.Count == 0 && frame["tags"] is not JsonObject { Count: > 0 }) yield return name + " has no \"refs\": nothing would be drawn";
            foreach (var group in new[] { "refs", "tags", "marks" })
                foreach (var kv in frame[group] as JsonObject ?? [])
                {
                    var target = group == "marks" ? kv.Key : (string?)kv.Value ?? "";
                    if (!ids.Contains(target)) yield return $"{name}: {group} \"{kv.Key}\" points at {target}, which is not a commit";
                    if (group == "marks" && !Marks.Contains((string?)kv.Value ?? "")) yield return $"{name}: mark \"{kv.Value}\" is unknown (good, bad, test or skip)";
                }
            foreach (var d in frame["dangling"] as JsonArray ?? [])
                if (!ids.Contains((string?)d ?? "")) yield return $"{name}: dangling \"{d}\" is not a commit";
            if ((string?)frame["head"] is { } head && !refs.ContainsKey(head) && !ids.Contains(head))
                yield return $"{name}: head \"{head}\" is neither a branch in refs nor a commit id";
        }
    }
}
