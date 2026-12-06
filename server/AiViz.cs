using System.Text.Json.Nodes;

namespace CodeDojo;

/// <summary>
/// `dojo validate` for the AI topic's learn-card visuals (<c>"aiviz"</c>, drawn by ui/aiviz.js): the request/response
/// inspector, the agent-loop timeline and the context-window bar. Catches what would draw a wrong picture: a model with no
/// price, usage that is not numbers, a tool_result turn whose tools were never called, an assistant turn that asks for
/// tools but stops with end_turn, a request bigger than the window.
/// </summary>
public static class AiViz
{
    static readonly string[] Kinds = ["inspector", "loop", "context"];
    static readonly string[] Models = ["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "claude-fable-5-2"];
    static readonly string[] Stops = ["end_turn", "tool_use", "max_tokens", "refusal", "stop_sequence", "pause_turn"];
    static readonly string[] SegmentKinds = ["system", "tools", "history", "documents", "user", "thinking"];
    static readonly string[] UsageKeys = ["input", "output", "cacheRead", "cacheWrite", "input_tokens", "output_tokens", "cache_read_input_tokens", "cache_creation_input_tokens"];

    public static IEnumerable<string> Check(JsonObject step)
    {
        if (step["aiviz"] is not { } node) yield break;
        if ((string?)step["type"] != "learn") yield return "\"aiviz\" only works on learn cards";
        if (node is not JsonObject viz) { yield return "\"aiviz\" must be an object"; yield break; }
        var kind = (string?)viz["kind"] ?? "";
        if (!Kinds.Contains(kind)) { yield return $"aiviz kind \"{kind}\" is unknown (use {string.Join(", ", Kinds)})"; yield break; }
        if ((string?)viz["model"] is { } m && !Models.Contains(m)) yield return $"aiviz {kind}: model {m} has no price (use {string.Join(", ", Models)})";
        var issues = kind switch { "inspector" => Inspector(viz), "loop" => Loop(viz), _ => Context(viz) };
        foreach (var i in issues) yield return "aiviz " + kind + ": " + i;
    }

    static IEnumerable<string> Inspector(JsonObject viz)
    {
        var calls = (viz["calls"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (calls.Count == 0) { yield return "needs \"calls\""; yield break; }
        var n = 0;
        foreach (var c in calls)
        {
            n++;
            if (c["request"] is not JsonObject req) { yield return $"call {n} needs a \"request\" object (the JSON body sent)"; continue; }
            if ((string?)req["model"] is { } model && !Models.Contains(model)) yield return $"call {n}: model {model} has no price";
            if (req["messages"] is not JsonArray) yield return $"call {n}: a Messages API request has \"messages\"";
            foreach (var banned in new[] { "temperature", "top_p", "top_k" })
                if (req.ContainsKey(banned) && (int?)c["status"] is not 400) yield return $"call {n}: {banned} is rejected on API version 2026-10-21; show it only on a call with status 400";
            var status = (int?)c["status"] ?? 200;
            if (c["response"] is not JsonObject res) { yield return $"call {n} needs a \"response\" object"; continue; }
            if (status >= 400 && (string?)res["type"] != "error") yield return $"call {n}: status {status} needs an error body ({{\"type\":\"error\",\"error\":{{...}}}})";
            if (status < 400 && res["stream"] is null)
            {
                if ((string?)res["stop_reason"] is { } stop && !Stops.Contains(stop)) yield return $"call {n}: stop_reason {stop} is not one the API sends";
                foreach (var u in Usage(res["usage"], $"call {n}")) yield return u;
                var tools = (res["content"] as JsonArray ?? []).OfType<JsonObject>().Count(b => (string?)b["type"] == "tool_use");
                if (tools > 0 && (string?)res["stop_reason"] != "tool_use") yield return $"call {n}: content has tool_use blocks, so stop_reason is tool_use";
            }
            if (c["notes"] is { } notes && notes is not JsonObject) yield return $"call {n}: \"notes\" must be an object of key -> sentence";
        }
    }

    static IEnumerable<string> Loop(JsonObject viz)
    {
        var turns = (viz["turns"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (turns.Count == 0) { yield return "needs \"turns\""; yield break; }
        if ((string?)turns[0]["type"] != "model") yield return "the first turn is a model turn";
        HashSet<string>? pending = null;
        for (var i = 0; i < turns.Count; i++)
        {
            var t = turns[i];
            var type = (string?)t["type"];
            var where = $"turn {i + 1}";
            if (type == "model")
            {
                if (pending is { Count: > 0 }) yield return $"{where}: the tool calls before it never got a tool_result turn";
                var stop = (string?)t["stop"] ?? "";
                if (!Stops.Contains(stop)) yield return $"{where}: \"stop\" must be one of {string.Join(", ", Stops)}";
                foreach (var u in Usage(t["usage"], where)) yield return u;
                var calls = (t["calls"] as JsonArray ?? []).OfType<JsonObject>().Select(c => (string?)c["name"] ?? "").ToList();
                if (stop == "tool_use" && calls.Count == 0) yield return $"{where}: stop tool_use needs \"calls\"";
                if (stop != "tool_use" && calls.Count > 0) yield return $"{where}: \"calls\" only come with stop tool_use";
                pending = [.. calls];
            }
            else if (type == "tools")
            {
                if (pending is null || pending.Count == 0) { yield return $"{where}: a tools turn follows a model turn that called tools"; continue; }
                var results = (t["results"] as JsonArray ?? []).OfType<JsonObject>().Select(r => (string?)r["name"] ?? "").ToList();
                if (t["approval"] is null && results.Count == 0) yield return $"{where}: needs \"results\"";
                foreach (var r in results) if (!pending.Contains(r)) yield return $"{where}: result for {r}, which the model did not call";
                if (t["approval"] is null) pending.Clear();
            }
            else yield return $"{where}: \"type\" must be model or tools";
        }
    }

    static IEnumerable<string> Context(JsonObject viz)
    {
        var segs = (viz["segments"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (segs.Count == 0) { yield return "needs \"segments\""; yield break; }
        long used = 0;
        foreach (var s in segs)
        {
            if ((string?)s["kind"] is not { } k || !SegmentKinds.Contains(k)) yield return $"segment kind must be one of {string.Join(", ", SegmentKinds)}";
            if (Num(s["tokens"]) is not { } t || t <= 0) yield return "every segment needs \"tokens\" above 0";
            else used += (long)t;
        }
        if (viz["growth"] is JsonObject g)
        {
            if (Num(g["perTurn"]) is not { } p || p <= 0 || Num(g["turns"]) is not { } n || n < 1) yield return "growth needs perTurn and turns";
            else used += (long)(p * n);
        }
        var window = Num(viz["window"]) ?? 1_000_000;
        if (used + (Num(viz["maxTokens"]) ?? 0) > window && viz["growth"] is null) yield return "the request is bigger than the window (use growth to show it filling up)";
    }

    static IEnumerable<string> Usage(JsonNode? node, string where)
    {
        if (node is null) yield break;
        if (node is not JsonObject u) { yield return $"{where}: usage must be an object"; yield break; }
        foreach (var (k, v) in u)
        {
            if (!UsageKeys.Contains(k)) continue;
            if (Num(v) is not { } d || d < 0) yield return $"{where}: usage {k} must be a number of at least 0";
        }
    }

    static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : n is JsonValue v2 && v2.TryGetValue<long>(out var l) ? l : null;
}
