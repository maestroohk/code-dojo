using Microsoft.AspNetCore.Http;
using CodeDojo;

namespace CodeDojo.Tests;

/// <summary>Learner profiles and sign-in (Profiles.cs).</summary>
public sealed class ProfilesTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "dojo-profiles-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static HttpContext Request(string? profile = null, string? sessionFor = null, string? token = null)
    {
        var ctx = new DefaultHttpContext();
        var cookies = new List<string>();
        if (profile is not null) cookies.Add($"{Profiles.Cookie}={profile}");
        if (sessionFor is not null) cookies.Add($"{Profiles.SessionCookie(sessionFor)}={token}");
        if (cookies.Count > 0) ctx.Request.Headers.Cookie = string.Join("; ", cookies);
        return ctx;
    }

    [Fact]
    public void Main_profile_keeps_the_existing_state_folder()
    {
        using var p = new Profiles(_dir, null, timers: false);
        Assert.Equal(_dir, p.DirOf(Profiles.MainId));
        Assert.Equal(Profiles.MainId, p.Resolve(Request()));
        Assert.Equal(Profiles.MainId, p.Resolve(Request("nobody")));   // an unknown cookie falls back to main
    }

    [Fact]
    public void A_new_profile_gets_its_own_folder_and_survives_a_restart()
    {
        string id;
        using (var p = new Profiles(_dir, null, timers: false))
        {
            var (entry, error) = p.Create("  Sam   Rivera ", null);
            Assert.Null(error);
            id = entry!.Id;
            Assert.Equal("sam-rivera", id);
            Assert.Equal("Sam Rivera", entry.Name);
            Assert.True(Directory.Exists(p.DirOf(id)));
            Assert.NotEqual(p.DirOf(Profiles.MainId), p.DirOf(id));
            Assert.Equal(id, p.Resolve(Request(id)));
            Assert.NotNull(p.Create("sam rivera", null).Error);   // names are unique, ignoring case
            Assert.NotNull(p.Create("   ", null).Error);
        }
        using var again = new Profiles(_dir, null, timers: false);
        Assert.Contains(again.List(), e => e.Id == id);
    }

    [Fact]
    public void A_password_locks_the_profile_until_signed_in()
    {
        using var p = new Profiles(_dir, null, timers: false);
        var id = p.Create("Ana", null).Profile!.Id;
        Assert.True(p.Unlocked(Request(id), id));
        Assert.Null(p.SetPassword(id, null, "test-pass-1"));
        Assert.False(p.Unlocked(Request(id), id));

        Assert.Null(p.SignIn(id, "wrong").Token);
        var (token, error) = p.SignIn(id, "test-pass-1");
        Assert.Null(error);
        Assert.True(p.Unlocked(Request(id, id, token), id));
        Assert.False(p.Unlocked(Request(id, id, "forged"), id));

        // The session is kept across a restart; only its hash is on disk.
        using (var again = new Profiles(_dir, null, timers: false)) Assert.True(again.Unlocked(Request(id, id, token), id));
        Assert.DoesNotContain(token!, File.ReadAllText(Path.Combine(_dir, "sessions.json")));
        Assert.DoesNotContain("test-pass-1", File.ReadAllText(Path.Combine(_dir, "profiles.json")));

        // Changing the password needs the current one, and ends old sessions.
        Assert.NotNull(p.SetPassword(id, "wrong", "next-pass"));
        Assert.Null(p.SetPassword(id, "test-pass-1", "next-pass"));
        Assert.False(p.Unlocked(Request(id, id, token), id));
        // Removing it opens the profile again.
        Assert.Null(p.SetPassword(id, "next-pass", null));
        Assert.True(p.Unlocked(Request(id), id));
    }

    [Fact]
    public void Repeated_wrong_passwords_pause_sign_in()
    {
        using var p = new Profiles(_dir, null, timers: false);
        var id = p.Create("Lee", null).Profile!.Id;
        p.SetPassword(id, null, "test-pass-1");
        for (var i = 0; i < 5; i++) p.SignIn(id, "wrong");
        var (token, error) = p.SignIn(id, "test-pass-1");
        Assert.Null(token);
        Assert.Contains("Wait", error);
    }

    [Fact]
    public void Removing_a_profile_keeps_its_files_aside_and_main_stays()
    {
        using var p = new Profiles(_dir, null, timers: false);
        var id = p.Create("Kim", null).Profile!.Id;
        File.WriteAllText(Path.Combine(p.DirOf(id), "progress.json"), "{}");
        var (kept, error) = p.Remove(id);
        Assert.Null(error);
        Assert.False(p.Exists(id));
        Assert.True(File.Exists(Path.Combine(kept!, "progress.json")));
        Assert.NotNull(p.Remove(Profiles.MainId).Error);
    }
}
