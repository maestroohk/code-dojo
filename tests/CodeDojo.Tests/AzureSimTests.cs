using System.Diagnostics;
using CodeDojo;

namespace CodeDojo.Tests;

/// <summary>
/// The Azure builder's simulator (ui/azuresim.js) is a plain ES module, so it is checked by azuresim.test.mjs under
/// Node: every graded challenge's setup fails, its solution passes with 3 stars and par is the solution's cost, and the
/// platform rules (control plane vs data plane, private endpoint DNS, Front Door locking, shared keys, Entra-only SQL)
/// hold. Returns early when Node is missing.
/// </summary>
public class AzureSimTests
{
    static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var d = new DirectoryInfo(Path.GetDirectoryName(here)!); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ui", "azuresim.js"))) return d.FullName;
        throw new DirectoryNotFoundException("repository root (ui/azuresim.js)");
    }

    [Fact]
    public async Task Azure_simulator_passes_its_node_checks()
    {
        var node = CodeSpaces.NodeExe();
        if (node is null) return;                           // no Node on this machine
        var root = RepoRoot();
        var script = Path.Combine(root, "tests", "CodeDojo.Tests", "azuresim.test.mjs");
        Assert.True(File.Exists(script), script);

        var psi = new ProcessStartInfo(node) { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(script);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        await p.WaitForExitAsync(cts.Token);
        var output = await stdout + await stderr;

        Assert.True(p.ExitCode == 0, output);
        Assert.Contains("checks passed", output);
    }

    [Fact]
    public void Lab_steps_see_every_azurebuild_challenge()
    {
        var all = LabSteps.Challenges(Path.Combine(RepoRoot(), "ui"), "azurebuild");
        foreach (var id in new[] { "mi-vault", "contributor-trap", "kv-reference", "storage-nokeys", "sql-entra", "sql-private", "dns-trap", "frontdoor-only", "one-identity", "policies-to-rbac", "baseline" })
            Assert.True(all.TryGetValue(id, out var xp) && xp > 0, $"{id} in {string.Join(", ", all.Keys)}");
        Assert.Equal(0, all["sandbox"]);
    }
}
