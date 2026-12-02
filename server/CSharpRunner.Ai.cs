using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeDojo;

/// <summary>
/// The official Anthropic C# SDK for learner programs ("framework": "anthropic", "web+anthropic", "xunit+anthropic";
/// tracks/ai). The server already references the <c>Anthropic</c> package for the tutor (Tutor.cs), so its output folder
/// holds Anthropic.dll and its one dependency that is not in the shared framework (Microsoft.Extensions.AI.Abstractions).
/// Like EF Core they are copied once into a cache folder keyed by their versions and loaded from there by a resolver.
///
/// Graded code never reaches the network. The learner's real SDK code runs; the hidden tests hand it an HttpClient over
/// <c>FakeClaude</c>, a fake HttpMessageHandler that answers with canned Messages API responses (JSON or server-sent
/// events) and records every request the SDK put on the wire, exactly as tests/CodeDojo.Tests/TutorTests.cs does. Web
/// steps get the same fake as the primary handler of every IHttpClientFactory client (a hosting startup). As a safety net
/// the run's environment carries no Anthropic credentials and points ANTHROPIC_BASE_URL at a closed loopback port, so a
/// client built without the fake fails to connect instead of calling the real API.
///
/// Each call is also written to dojo-ai.json (key redacted), which the check result carries back to the page as a
/// request/response inspector with tokens and cost.
/// </summary>
public sealed partial class CSharpRunner
{
    readonly Lazy<AiLib> _ai = new(() => AiLib.Prepare(), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Does a step's "framework" ("anthropic", "web+anthropic", "xunit+anthropic") ask for the Anthropic SDK?</summary>
    public static bool HasAnthropic(string? framework) =>
        (framework ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains("anthropic", StringComparer.OrdinalIgnoreCase);

    /// <summary>The file a run leaves behind with every call the fake API answered (read by Checker).</summary>
    public const string AiDumpFile = "dojo-ai.json";

    /// <summary>A closed loopback port: a client that bypasses the fake fails to connect, it never reaches the real API.</summary>
    public const string BlackholeBaseUrl = "http://127.0.0.1:9";

    sealed class AiLib
    {
        public required List<MetadataReference> Refs { get; init; }
        public required string Dir { get; init; }
        public required SyntaxTree Support { get; init; }
        public required SyntaxTree ConsoleSupport { get; init; }
        public required SyntaxTree WebSupport { get; init; }

        static readonly string[] Managed = ["Anthropic.dll", "Microsoft.Extensions.AI.Abstractions.dll"];

        public static AiLib Prepare()
        {
            var src = Path.GetDirectoryName(typeof(Anthropic.AnthropicClient).Assembly.Location)!;
            var files = Managed.Select(f => Path.Combine(src, f)).Where(File.Exists).ToList();
            if (!files.Any(f => Path.GetFileName(f) == "Anthropic.dll"))
                throw new InvalidOperationException("The Anthropic SDK is missing next to the server: build it (dotnet build server).");
            var key = string.Join("|", files.Select(f => { var i = new FileInfo(f); return $"{i.Name}:{i.Length}:{i.LastWriteTimeUtc.Ticks}"; }));
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12].ToLowerInvariant();
            var dir = Path.Combine(Path.GetTempPath(), "code-dojo", "anthropic-" + hash);
            var ready = Path.Combine(dir, ".ready");
            // Temp cleaners can delete the DLLs and leave the marker: check the files too.
            if (File.Exists(ready) && files.Any(f => !File.Exists(Path.Combine(dir, Path.GetFileName(f)))))
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            if (!File.Exists(ready))
            {
                var staging = dir + "-" + Guid.NewGuid().ToString("N")[..8];
                Directory.CreateDirectory(staging);
                foreach (var f in files) File.Copy(f, Path.Combine(staging, Path.GetFileName(f)), true);
                File.WriteAllText(Path.Combine(staging, ".ready"), key);
                try { Directory.Move(staging, dir); }
                catch (IOException) { try { Directory.Delete(staging, true); } catch { } }
                if (!File.Exists(ready)) throw new InvalidOperationException("could not prepare the Anthropic SDK folder " + dir);
            }
            return new AiLib
            {
                Dir = dir,
                Refs = files.Select(f => (MetadataReference)MetadataReference.CreateFromFile(Path.Combine(dir, Path.GetFileName(f)))).ToList(),
                Support = CSharpSyntaxTree.ParseText(AiSupportSource, Parse, path: "DojoAi.cs", encoding: Encoding.UTF8),
                ConsoleSupport = CSharpSyntaxTree.ParseText(AiConsoleSupportSource, Parse, path: "DojoAiConsole.cs", encoding: Encoding.UTF8),
                WebSupport = CSharpSyntaxTree.ParseText(AiWebSupportSource, Parse, path: "DojoAiWeb.cs", encoding: Encoding.UTF8),
            };
        }
    }

    string AiRuntimeConfig(string aiDir, string? efDir) => System.Text.Json.JsonSerializer.Serialize(new
    {
        runtimeOptions = new
        {
            tfm = $"net{Environment.Version.Major}.0",
            frameworks = new[]
            {
                new { name = "Microsoft.NETCore.App", version = Environment.Version.ToString() },
                new { name = "Microsoft.AspNetCore.App", version = _webDirVersion },
            },
            configProperties = efDir is null
                ? new Dictionary<string, object> { ["Dojo.AiDir"] = aiDir }
                : new Dictionary<string, object> { ["Dojo.AiDir"] = aiDir, ["Dojo.LibDir"] = efDir },
        },
    });

    /// <summary>Console (and xUnit) programs: the usings the web support adds for web steps.</summary>
    const string AiConsoleSupportSource = """
        global using System.Net;
        global using System.Net.Http;
        global using System.Net.Http.Json;
        global using System.Text.Json;
        global using Microsoft.Extensions.Logging;
        """;

    /// <summary>
    /// Compiled into every Anthropic program: the usings of a project that calls Claude, a resolver for the SDK, the
    /// environment safety net, and FakeClaude, the fake Messages API the hidden tests (and the learner's own xUnit tests)
    /// hand to the SDK.
    /// </summary>
    const string AiSupportSource = """
        global using Anthropic;
        global using Anthropic.Exceptions;
        global using Anthropic.Models.Messages;
        global using System.Text.Json.Nodes;
        global using Microsoft.Extensions.Configuration;

        #nullable enable
        internal static class DojoAiInit
        {
            [System.Runtime.CompilerServices.ModuleInitializer]
            internal static void Init()
            {
                var dir = System.AppContext.GetData("Dojo.AiDir") as string;
                if (!string.IsNullOrEmpty(dir))
                    System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
                    {
                        var path = System.IO.Path.Combine(dir, name.Name + ".dll");
                        return System.IO.File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
                    };
                // Graded code never calls the real API: no credentials, and the default base URL is a closed port.
                Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);
                Environment.SetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN", null);
                Environment.SetEnvironmentVariable("ANTHROPIC_BASE_URL", "http://127.0.0.1:9");
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOJO_WEB_URL")))
                {
                    // Web steps: the app reads its key from configuration, as in production (here a made-up value the fake ignores),
                    // and the hosting startup below puts FakeClaude under every IHttpClientFactory client.
                    Environment.SetEnvironmentVariable("Anthropic__ApiKey", FakeClaude.TestKey);
                    var startups = Environment.GetEnvironmentVariable("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES");
                    var me = typeof(DojoAiInit).Assembly.GetName().Name;
                    if (string.IsNullOrEmpty(startups)) Environment.SetEnvironmentVariable("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", me);
                }
            }
        }

        /// <summary>One request the SDK sent to the fake API, and what the fake answered.</summary>
        public sealed record FakeCall(HttpMethod Method, string Path, IReadOnlyDictionary<string, string> Headers, JsonObject Body, int Status, string Response);

        /// <summary>
        /// A fake Messages API for tests: queue the responses, give the SDK an HttpClient over it, then assert on what was sent.
        /// Nothing reaches the network. An empty queue answers 500 "no more replies queued" (or repeats the last reply with Forever()).
        /// </summary>
        public sealed class FakeClaude : HttpMessageHandler
        {
            /// <summary>A made-up key for tests. Only the fake ever sees it.</summary>
            public const string TestKey = "test-key-for-the-fake-api-only-0000";

            sealed record Canned(int Status, string Body, string ContentType, IReadOnlyDictionary<string, string> Headers);

            readonly Queue<Canned> _queue = new();
            Canned? _last;
            bool _forever;
            readonly List<FakeCall> _calls = [];
            static readonly object DumpGate = new();
            static readonly List<JsonObject> Dumped = [];
            static int _ids;

            /// <summary>The fake under every IHttpClientFactory client of a web step (FakeClaude.Shared.Reply(...) in DojoTests).</summary>
            public static FakeClaude Shared { get; } = new();

            /// <summary>Every request so far, oldest first.</summary>
            public List<FakeCall> Calls { get { lock (_calls) return [.. _calls]; } }
            public FakeCall? Last { get { lock (_calls) return _calls.Count > 0 ? _calls[^1] : null; } }

            /// <summary>Queue a JSON response (200 by default). Errors get retry-after: 0 so SDK retries are instant.</summary>
            public FakeClaude Reply(string json, int status = 200, params (string Name, string Value)[] headers)
            {
                var h = headers.ToDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase);
                if (status >= 400 && !h.ContainsKey("retry-after")) h["retry-after"] = "0";
                lock (_queue) _queue.Enqueue(new(status, json, "application/json", h));
                return this;
            }

            /// <summary>Queue a streamed response: server-sent events (build them with Sse or StreamText).</summary>
            public FakeClaude ReplyStream(string sse)
            {
                lock (_queue) _queue.Enqueue(new(200, sse, "text/event-stream", new Dictionary<string, string>()));
                return this;
            }

            /// <summary>When the queue is empty, keep answering with the last reply (a model that never stops calling a tool).</summary>
            public FakeClaude Forever() { _forever = true; return this; }

            /// <summary>The next request gets no answer at all until the caller cancels it (a hung connection).</summary>
            public FakeClaude Hang()
            {
                lock (_queue) _queue.Enqueue(new(-1, "", "application/json", new Dictionary<string, string>()));
                return this;
            }

            bool _rules = true;
            /// <summary>Turn off the API's request rules (on by default), to see what a broken request would have done.</summary>
            public FakeClaude Lenient() { _rules = false; return this; }

            static readonly string[] KnownModels = ["claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5", "claude-sonnet-5", "claude-haiku-5-5", "claude-haiku-4-5",
                "claude-fable-5-2", "claude-fable-5-1", "claude-fable-5", "claude-opus-4-8", "claude-opus-4-7", "claude-opus-4-6", "claude-sonnet-4-6"];
            static readonly string[] NoForcedTools = ["claude-opus-5-5", "claude-sonnet-5-5", "claude-fable-5-2", "claude-fable-5-1"];

            /// <summary>
            /// The request rules of the real Messages API (API version 2026-10-21) that lessons rely on. Messages quoted from
            /// the API reference where it gives them; the others say the same thing in the API's style.
            /// </summary>
            static Canned? Reject(string path, Dictionary<string, string> headers, JsonObject body)
            {
                Canned Bad(int status, string type, string message) => new(status, Error(type, message), "application/json", new Dictionary<string, string>());
                if (!path.EndsWith("/v1/messages", StringComparison.Ordinal)) return null;
                if (!headers.ContainsKey("x-api-key") && !headers.ContainsKey("authorization")) return Bad(401, "authentication_error", "x-api-key header is required");
                if (!headers.ContainsKey("anthropic-version")) return Bad(400, "invalid_request_error", "anthropic-version: header is required");
                var model = (string?)body["model"];
                if (string.IsNullOrEmpty(model)) return Bad(400, "invalid_request_error", "model: Field required");
                if (!KnownModels.Contains(model)) return Bad(404, "not_found_error", $"model: {model}");
                if (body["max_tokens"] is null) return Bad(400, "invalid_request_error", "max_tokens: Field required");
                foreach (var p in new[] { "temperature", "top_p", "top_k" })
                    if (body.ContainsKey(p)) return Bad(400, "invalid_request_error", $"{p}: sampling parameters are not supported for this model; remove `{p}`");
                var thinking = (string?)body["thinking"]?["type"];
                if (thinking == "disabled" && model == "claude-opus-5-5") return Bad(400, "invalid_request_error", "\"thinking.type.disabled\" is not supported for this model");
                if (thinking == "enabled" && model.StartsWith("claude-opus-5", StringComparison.Ordinal)) return Bad(400, "invalid_request_error", "\"thinking.type.enabled\" is not supported for this model. Use thinking.type.adaptive and output_config.effort");
                if ((string?)body["tool_choice"]?["type"] is "any" or "tool" && NoForcedTools.Contains(model))
                    return Bad(400, "invalid_request_error", "tool_choice: type \"tool\" and \"any\" are not supported for this model.");
                if (body["messages"] is not JsonArray messages || messages.Count == 0) return Bad(400, "invalid_request_error", "messages: at least one message is required");
                if ((string?)messages[^1]?["role"] == "assistant")
                    return Bad(400, "invalid_request_error", "This model does not support assistant message prefill. The conversation must end with a user message.");
                // Every tool_use needs its tool_result in the very next message, and every tool_result needs its tool_use.
                for (var i = 0; i < messages.Count; i++)
                {
                    var uses = Blocks(messages[i]).Where(b => (string?)b["type"] == "tool_use").Select(b => (string?)b["id"] ?? "").ToList();
                    var results = i + 1 < messages.Count ? Blocks(messages[i + 1]).Where(b => (string?)b["type"] == "tool_result").Select(b => (string?)b["tool_use_id"] ?? "").ToList() : [];
                    var missing = uses.Where(u => !results.Contains(u)).ToList();
                    if (uses.Count > 0 && missing.Count > 0)
                        return Bad(400, "invalid_request_error", $"messages.{i + 1}: `tool_use` ids were found without `tool_result` blocks immediately after: {string.Join(", ", missing)}. Each `tool_use` block must have a corresponding `tool_result` block in the next message.");
                    var ownResults = Blocks(messages[i]).Where(b => (string?)b["type"] == "tool_result").Select(b => (string?)b["tool_use_id"] ?? "").ToList();
                    var before = i > 0 ? Blocks(messages[i - 1]).Where(b => (string?)b["type"] == "tool_use").Select(b => (string?)b["id"] ?? "").ToHashSet() : [];
                    if (ownResults.FirstOrDefault(r => !before.Contains(r)) is { } stray)
                        return Bad(400, "invalid_request_error", $"messages.{i}.content: unexpected `tool_use_id` found in `tool_result` blocks: {stray}. Each `tool_result` block must have a corresponding `tool_use` block in the previous message.");
                }
                var marks = CountKey(body, "cache_control");
                if (body["cache_control"] is not null) marks--;   // automatic caching uses a slot too, but only when it places one
                if (marks > 4) return Bad(400, "invalid_request_error", $"A maximum of 4 blocks with cache_control may be provided. Found {marks}.");
                if (body["output_config"]?["format"]?["schema"] is JsonObject schema && LooseObject(schema) is { } where)
                    return Bad(400, "invalid_request_error", $"output_config.format.schema{where}: For 'object' type, 'additionalProperties' must be explicitly set to false");
                foreach (var tool in (body["tools"] as JsonArray ?? []).OfType<JsonObject>())
                    if ((bool?)tool["strict"] == true && tool["input_schema"] is JsonObject ts && LooseObject(ts) is { } tw)
                        return Bad(400, "invalid_request_error", $"tools.{(string?)tool["name"]}.input_schema{tw}: For 'object' type, 'additionalProperties' must be explicitly set to false");
                return null;
            }

            static IEnumerable<JsonObject> Blocks(JsonNode? message) => (message?["content"] as JsonArray ?? []).OfType<JsonObject>();

            static int CountKey(JsonNode? node, string key) => node switch
            {
                JsonObject o => (o.ContainsKey(key) && o[key] is not null ? 1 : 0) + o.Sum(kv => CountKey(kv.Value, key)),
                JsonArray a => a.Sum(x => CountKey(x, key)),
                _ => 0,
            };

            /// <summary>The path of the first object schema without additionalProperties: false (structured outputs need it on every object).</summary>
            static string? LooseObject(JsonObject schema, string at = "")
            {
                if ((string?)schema["type"] == "object" && (schema["additionalProperties"] is not JsonValue ap || !ap.TryGetValue<bool>(out var b) || b)) return at;
                foreach (var (k, v) in schema["properties"] as JsonObject ?? new JsonObject())
                    if (v is JsonObject p && LooseObject(p, $"{at}.properties.{k}") is { } w) return w;
                if (schema["items"] is JsonObject items && LooseObject(items, at + ".items") is { } wi) return wi;
                return null;
            }

            public HttpClient Http() => new(this, disposeHandler: false) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

            /// <summary>An SDK client over this fake: the test key, no retries unless asked for.</summary>
            public AnthropicClient Client(int maxRetries = 0) => new() { ApiKey = TestKey, HttpClient = Http(), MaxRetries = maxRetries };

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var h in request.Headers) headers[h.Key.ToLowerInvariant()] = string.Join(",", h.Value);
                if (request.Content is not null) foreach (var h in request.Content.Headers) headers[h.Key.ToLowerInvariant()] = string.Join(",", h.Value);
                var text = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
                JsonObject body;
                try { body = JsonNode.Parse(text) as JsonObject ?? new JsonObject(); } catch (JsonException) { body = new JsonObject { ["(not JSON)"] = text }; }
                Canned reply;
                var path = request.RequestUri?.AbsolutePath ?? "";
                // A request the real API would reject gets the same error, and does not use up a queued reply.
                if (_rules && Reject(path, headers, body) is { } rejected) reply = rejected;
                else lock (_queue)
                {
                    if (_queue.Count > 0) reply = _last = _queue.Dequeue();
                    else if (_forever && _last is not null) reply = _last;
                    else reply = new(500, Error("api_error", "the test has no more replies queued"), "application/json", new Dictionary<string, string> { ["retry-after"] = "0" });
                }
                var call = new FakeCall(request.Method, path, headers, body, reply.Status == -1 ? 0 : reply.Status, reply.Body);
                lock (_calls) _calls.Add(call);
                if (reply.Status == -1)
                {
                    // Hang(): no answer until the caller gives up (its timeout or cancellation token).
                    await Task.Delay(System.Threading.Timeout.Infinite, ct);
                }
                Dump(request, call, reply.ContentType);
                var res = new HttpResponseMessage((HttpStatusCode)reply.Status) { Content = new StringContent(reply.Body, Encoding.UTF8, reply.ContentType), RequestMessage = request };
                res.Headers.TryAddWithoutValidation("request-id", "req_fake_" + _calls.Count);
                foreach (var (k, v) in reply.Headers) res.Headers.TryAddWithoutValidation(k, v);
                return res;
            }

            /// <summary>Writes every call so far to dojo-ai.json for the inspector on the page. Credentials are never written.</summary>
            static void Dump(HttpRequestMessage request, FakeCall call, string contentType)
            {
                try
                {
                    var head = new JsonObject();
                    foreach (var (k, v) in call.Headers.OrderBy(h => h.Key))
                        head[k] = k is "authorization" or "x-api-key" ? (v.StartsWith("Bearer ", StringComparison.Ordinal) ? "Bearer ••••" : "••••") : v;
                    JsonNode? response;
                    if (contentType == "text/event-stream") response = new JsonObject { ["stream"] = new JsonArray(SseEvents(call.Response).Select(e => (JsonNode?)e).ToArray()) };
                    else { try { response = JsonNode.Parse(call.Response); } catch (JsonException) { response = call.Response; } }
                    var entry = new JsonObject
                    {
                        ["method"] = call.Method.Method, ["host"] = request.RequestUri?.Host, ["path"] = call.Path, ["status"] = call.Status,
                        ["headers"] = head, ["request"] = call.Body.DeepClone(), ["response"] = response,
                    };
                    lock (DumpGate)
                    {
                        if (Dumped.Count >= 40) return;
                        Dumped.Add(entry);
                        File.WriteAllText("dojo-ai.json", new JsonObject { ["calls"] = new JsonArray(Dumped.Select(d => (JsonNode?)d.DeepClone()).ToArray()) }.ToJsonString());
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            static IEnumerable<JsonNode> SseEvents(string sse)
            {
                foreach (var block in sse.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
                {
                    var data = string.Join("\n", block.Split('\n').Where(l => l.StartsWith("data:", StringComparison.Ordinal)).Select(l => l[5..].Trim()));
                    JsonNode? node = null;
                    try { node = JsonNode.Parse(data); } catch (JsonException) { }
                    if (node is not null) yield return node;
                }
            }

            // ------------------------------------------------------------ builders for canned responses

            /// <summary>A Messages API response: stop reason, usage and content blocks (Text, ToolUse, Thinking).</summary>
            public static string Message(string stopReason, params JsonObject[] content) => Message(Usage(), stopReason, content);

            /// <summary>A response with this usage (build it with Usage(input, output, cacheWrite, cacheRead)).</summary>
            public static string Message(JsonObject usage, string stopReason, params JsonObject[] content) => new JsonObject
            {
                ["id"] = "msg_fake_" + Interlocked.Increment(ref _ids),
                ["type"] = "message",
                ["role"] = "assistant",
                ["model"] = "claude-opus-5-5",
                ["content"] = new JsonArray(content.Select(c => (JsonNode?)c.DeepClone()).ToArray()),
                ["stop_reason"] = stopReason,
                ["stop_sequence"] = null,
                ["stop_details"] = null,
                ["container"] = null,
                ["usage"] = usage,
            }.ToJsonString();

            /// <summary>Like Message, with the model id the response names (it echoes the request's model).</summary>
            public static string MessageFrom(string model, JsonObject usage, string stopReason, params JsonObject[] content)
            {
                var m = JsonNode.Parse(Message(usage, stopReason, content))!.AsObject();
                m["model"] = model;
                return m.ToJsonString();
            }

            /// <summary>A refusal: stop_reason "refusal" with the structured stop_details the API sends.</summary>
            public static string Refusal(string category = "cyber") => new JsonObject
            {
                ["id"] = "msg_fake_refusal", ["type"] = "message", ["role"] = "assistant", ["model"] = "claude-opus-5-5",
                ["content"] = new JsonArray(),
                ["stop_reason"] = "refusal", ["stop_sequence"] = null,
                ["stop_details"] = new JsonObject { ["type"] = "refusal", ["category"] = category, ["explanation"] = "This request was declined by a safety classifier." },
                ["container"] = null, ["usage"] = Usage(40, 0),
            }.ToJsonString();

            public static JsonObject Usage(long input = 10, long output = 5, long cacheWrite = 0, long cacheRead = 0) => new()
            {
                ["input_tokens"] = input, ["output_tokens"] = output,
                ["cache_creation_input_tokens"] = cacheWrite, ["cache_read_input_tokens"] = cacheRead,
                ["cache_creation"] = null, ["server_tool_use"] = null, ["service_tier"] = "standard",
            };

            public static JsonObject Text(string text) => new() { ["type"] = "text", ["text"] = text, ["citations"] = null };

            public static JsonObject Thinking() => new() { ["type"] = "thinking", ["thinking"] = "", ["signature"] = "sig_fake" };

            /// <summary>A tool call: input is any object (an anonymous type, a dictionary or a JsonObject).</summary>
            public static JsonObject ToolUse(string id, string name, object input) => new()
            {
                ["type"] = "tool_use", ["id"] = id, ["name"] = name,
                ["input"] = input as JsonNode ?? JsonSerializer.SerializeToNode(input),
                ["caller"] = new JsonObject { ["type"] = "direct" },
            };

            /// <summary>An API error body, e.g. Error("rate_limit_error", "...") with Reply(json, 429).</summary>
            public static string Error(string type, string message) =>
                new JsonObject { ["type"] = "error", ["error"] = new JsonObject { ["type"] = type, ["message"] = message } }.ToJsonString();

            /// <summary>Server-sent events from (event, data) pairs.</summary>
            public static string Sse(params (string Event, JsonObject Data)[] events) =>
                string.Concat(events.Select(e => $"event: {e.Event}\ndata: {e.Data.ToJsonString()}\n\n"));

            /// <summary>A whole streamed text answer: message_start, one text block in these chunks, message_delta, message_stop.</summary>
            public static string StreamText(string stopReason, long inputTokens, long outputTokens, params string[] chunks)
            {
                var start = JsonNode.Parse(Message(Usage(inputTokens, 1), stopReason))!.AsObject();
                start["content"] = new JsonArray();
                start["stop_reason"] = null;
                var events = new List<(string, JsonObject)>
                {
                    ("message_start", new JsonObject { ["type"] = "message_start", ["message"] = start }),
                    ("content_block_start", new JsonObject { ["type"] = "content_block_start", ["index"] = 0, ["content_block"] = new JsonObject { ["type"] = "text", ["text"] = "", ["citations"] = null } }),
                };
                foreach (var c in chunks)
                    events.Add(("content_block_delta", new JsonObject { ["type"] = "content_block_delta", ["index"] = 0, ["delta"] = new JsonObject { ["type"] = "text_delta", ["text"] = c } }));
                events.Add(("content_block_stop", new JsonObject { ["type"] = "content_block_stop", ["index"] = 0 }));
                events.Add(("message_delta", new JsonObject
                {
                    ["type"] = "message_delta",
                    ["delta"] = new JsonObject { ["stop_reason"] = stopReason, ["stop_sequence"] = null, ["stop_details"] = null, ["container"] = null },
                    ["usage"] = new JsonObject { ["output_tokens"] = outputTokens, ["input_tokens"] = inputTokens, ["cache_creation_input_tokens"] = 0, ["cache_read_input_tokens"] = 0, ["server_tool_use"] = null },
                }));
                events.Add(("message_stop", new JsonObject { ["type"] = "message_stop" }));
                return Sse([.. events]);
            }

            // ------------------------------------------------------------ reading what was sent

            /// <summary>The text of every content block of a message param (string content or a list of text blocks).</summary>
            public static string TextOf(JsonNode? content) => content switch
            {
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                JsonArray a => string.Join("\n", a.Select(b => (string?)b?["text"] ?? (b?["content"] is { } inner ? TextOf(inner) : "")).Where(t => t.Length > 0)),
                _ => "",
            };

            /// <summary>The system prompt of a request body as text (a string or a list of text blocks).</summary>
            public static string SystemOf(JsonObject body) => TextOf(body["system"]);
        }

        /// <summary>A logger for tests: keeps every formatted message and its structured values.</summary>
        public sealed class FakeLogger : Microsoft.Extensions.Logging.ILogger
        {
            public sealed record Entry(Microsoft.Extensions.Logging.LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Values);
            public List<Entry> Entries { get; } = [];
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
            public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = new Dictionary<string, object?>();
                if (state is IEnumerable<KeyValuePair<string, object?>> kv) foreach (var (k, v) in kv) values[k] = v;
                lock (Entries) Entries.Add(new(logLevel, formatter(state, exception), values));
            }
            /// <summary>Everything logged, as one text (to check that nothing secret was written).</summary>
            public string All() { lock (Entries) return string.Join("\n", Entries.Select(e => e.Message + " " + string.Join(" ", e.Values.Values))); }
        }
        """;

    /// <summary>Web steps: FakeClaude becomes the primary handler of every client from IHttpClientFactory.</summary>
    const string AiWebSupportSource = """
        #nullable enable
        [assembly: Microsoft.AspNetCore.Hosting.HostingStartup(typeof(DojoAiStartup))]

        internal sealed class DojoAiStartup : Microsoft.AspNetCore.Hosting.IHostingStartup
        {
            public void Configure(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) => builder.ConfigureServices(services =>
                services.PostConfigureAll<Microsoft.Extensions.Http.HttpClientFactoryOptions>(o =>
                    o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = FakeClaude.Shared)));
        }
        """;
}
