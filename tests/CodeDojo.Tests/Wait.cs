using System.Diagnostics;

namespace CodeDojo.Tests;

/// <summary>
/// Waiting for something another process does (an app starts listening, a trace line arrives, a job ends).
/// How long that takes depends on how busy the machine is, so a test never sleeps a fixed time and then asserts:
/// it polls for the condition itself. The deadline is generous on purpose; it only decides how long a test that is
/// really broken takes to fail, and a passing test returns as soon as the condition holds.
/// </summary>
static class Wait
{
    public const int DefaultSeconds = 60;

    /// <summary>Reads until <paramref name="ready"/> accepts the value, and returns it. Fails, naming what it waited for, at the deadline.</summary>
    public static async Task<T> Until<T>(Func<T> read, Func<T, bool> ready, string what, int seconds = DefaultSeconds, int everyMs = 50)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            var value = read();
            if (ready(value)) return value;
            if (sw.Elapsed > TimeSpan.FromSeconds(seconds))
            {
                Assert.Fail($"Waited {seconds} s for {what}. Last seen: {Show(value)}");
                return value;
            }
            await Task.Delay(everyMs);
        }
    }

    public static async Task<T> Until<T>(Func<Task<T>> read, Func<T, bool> ready, string what, int seconds = DefaultSeconds, int everyMs = 50)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            var value = await read();
            if (ready(value)) return value;
            if (sw.Elapsed > TimeSpan.FromSeconds(seconds))
            {
                Assert.Fail($"Waited {seconds} s for {what}. Last seen: {Show(value)}");
                return value;
            }
            await Task.Delay(everyMs);
        }
    }

    public static Task Until(Func<bool> condition, string what, int seconds = DefaultSeconds, int everyMs = 50) =>
        Until(condition, ok => ok, what, seconds, everyMs);

    static string Show(object? value)
    {
        var text = value switch
        {
            null => "null",
            System.Text.Json.Nodes.JsonNode n => n.ToJsonString(),
            _ => value.ToString() ?? "",
        };
        return text.Length > 2000 ? text[..2000] + "…" : text;
    }
}
