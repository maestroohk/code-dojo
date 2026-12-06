using System.Text.Json.Nodes;
using CodeDojo;

namespace CodeDojo.Tests;

/// <summary>
/// "framework": "anthropic" steps (tracks/ai): learner code runs the real Anthropic SDK against FakeClaude, the fake
/// Messages API compiled into the program. Checks the request rules it shares with the real API, the request dump the
/// page's inspector reads (with the key hidden), and that a run never sees the user's own credentials.
/// These start real processes; nothing reaches the network.
/// </summary>
public class AiRunnerTests
{
    static readonly CSharpRunner Runner = new();
    static readonly Checker Checker = new(Runner);

    static string Why(CheckResult r) => string.Join("\n", r.Tests.Select(t => $"{t.Name}: {t.Detail}")) + "\n" + r.Stderr;

    [Theory]
    [InlineData("anthropic", true)]
    [InlineData("web+anthropic", true)]
    [InlineData("xunit+anthropic", true)]
    [InlineData("web", false)]
    [InlineData(null, false)]
    public void Framework_names_the_sdk(string? framework, bool expected) => Assert.Equal(expected, CSharpRunner.HasAnthropic(framework));

    [Fact]
    public async Task Fake_api_enforces_rules_and_dumps_calls_without_the_key()
    {
        var step = new JsonObject
        {
            ["type"] = "code",
            ["framework"] = "anthropic",
            ["template"] = """
                {{CODE}}
                var fake = new FakeClaude().Reply(FakeClaude.Message("end_turn", FakeClaude.Thinking(), FakeClaude.Text("hi")));
                var client = fake.Client();
                await Dojo.ThrowsAsync<AnthropicBadRequestException>("prefill is a 400", () => client.Messages.Create(new MessageCreateParams
                {
                    Model = "claude-opus-5-5", MaxTokens = 16,
                    Messages = [new UserMessageParam { Content = "q" }, new AssistantMessageParam { Content = "{" }],
                }));
                Dojo.Eq("the rejected request did not use up the reply", "hi", await Ask(client));
                Dojo.Eq("SDK sends API version 2026-10-21", "2026-10-21", fake.Last?.Headers.GetValueOrDefault("anthropic-version"));
                Dojo.Check("no Anthropic key in the environment", Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") is null, "");
                """,
        };
        const string code = """
            static async Task<string> Ask(AnthropicClient c)
            {
                var m = await c.Messages.Create(new MessageCreateParams { Model = "claude-opus-5-5", MaxTokens = 16, Messages = [new UserMessageParam { Content = "q" }] });
                return string.Concat(m.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
            }
            """;
        Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "should-never-reach-learner-code");
        try
        {
            var r = await Checker.Check(step, code);
            Assert.True(r.Passed, Why(r));
            var calls = r.Ai?["calls"] as JsonArray;
            Assert.NotNull(calls);
            Assert.Equal(2, calls!.Count);
            Assert.Equal(400, (int?)calls[0]?["status"]);
            Assert.Equal("Bearer ••••", (string?)calls[1]?["headers"]?["authorization"]);
            Assert.DoesNotContain(FakeKey, calls.ToJsonString());
        }
        finally { Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null); }
    }

    const string FakeKey = "test-key-for-the-fake-api-only-0000";
}
