using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CodeDojo;

/// <summary>
/// Learner profiles on one machine: each has its own progress, welcome answers, sync folder and backups
/// (one <see cref="ProgressSync"/> per profile). The main profile keeps the files where they always were
/// (.state/progress.json …), so an existing dojo keeps its progress; others live in .state/profiles/&lt;id&gt;/.
/// The list is .state/profiles.json. A request picks its profile by the X-Dojo-Profile header (set by the page
/// that loaded it, so an older tab keeps saving to its own learner) or else the dojo-profile cookie.
/// Machine-wide things stay shared: the tutor key, databases, live labs and code spaces.
///
/// A profile can have a password. Signing in gives the browser a session cookie for that profile
/// (dojo-session-&lt;id&gt;, a random token; only its SHA-256 is kept, in .state/sessions.json, so a restart keeps you
/// signed in). Requests for a locked profile's progress get 401 (<see cref="Guard"/>). Passwords are PBKDF2-SHA256.
/// This keeps people who share a machine out of each other's progress; it is not disk encryption: anyone who can
/// read the .state folder can read the files.
/// </summary>
public sealed partial class Profiles : IDisposable
{
    public const string Cookie = "dojo-profile", Header = "X-Dojo-Profile", MainId = "main";
    public static readonly string[] Colors = ["#d9773f", "#2f8f6b", "#3a7bd5", "#8a5cd0", "#c2457a", "#b8902a", "#4a9aa8", "#6b7785"];

    public sealed record Entry(string Id, string Name, string Color, string CreatedAt, string? Password = null);
    /// <summary>What the page sees: never the password hash.</summary>
    public sealed record View(string Id, string Name, string Color, string CreatedAt, bool HasPassword, bool Locked);
    sealed record FileShape(List<Entry> Profiles);

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    readonly string _stateDir, _file, _sessionFile;
    readonly Dictionary<string, (string Profile, DateTime Expires)> _sessions = new(StringComparer.Ordinal);   // sha256(token) -> profile
    readonly Dictionary<string, (int Fails, DateTime Until)> _fails = new(StringComparer.Ordinal);
    static readonly TimeSpan SessionLife = TimeSpan.FromDays(30);
    readonly NetLabs? _netlabs;
    readonly bool _timers;
    readonly object _lock = new();
    readonly Dictionary<string, ProgressSync> _syncs = new(StringComparer.Ordinal);
    List<Entry> _list;

    public Profiles(string stateDir, NetLabs? netlabs, bool timers = true)
    {
        _stateDir = stateDir;
        _file = Path.Combine(stateDir, "profiles.json");
        _sessionFile = Path.Combine(stateDir, "sessions.json");
        ReadSessions();
        _netlabs = netlabs;
        _timers = timers;
        _list = Read();
        foreach (var p in _list) Sync(p.Id);   // start each profile's sync timers
    }

    List<Entry> Read()
    {
        try
        {
            if (File.Exists(_file) && JsonSerializer.Deserialize<FileShape>(File.ReadAllText(_file), Json)?.Profiles is { Count: > 0 } list)
            {
                var clean = list.Where(p => p is not null && ValidId(p.Id)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
                if (!clean.Any(p => p.Id == MainId)) clean.Insert(0, MainEntry());
                return clean;
            }
        }
        catch (Exception e) when (e is JsonException or IOException) { }
        return [MainEntry()];
    }

    static Entry MainEntry() => new(MainId, "Main profile", Colors[0], DateTime.UtcNow.ToString("o"));

    void Write()
    {
        Directory.CreateDirectory(_stateDir);
        var tmp = _file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new FileShape(_list), Json));
        File.Move(tmp, _file, overwrite: true);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex IdPattern();
    static bool ValidId(string? id) => id is not null && IdPattern().IsMatch(id);
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorPattern();

    public string DirOf(string id) => id == MainId ? _stateDir : Path.Combine(_stateDir, "profiles", id);

    public IReadOnlyList<Entry> List() { lock (_lock) return [.. _list]; }

    public bool Exists(string? id) { lock (_lock) return id is not null && _list.Any(p => p.Id == id); }

    /// <summary>The profile a request is for: its header, else its cookie, else main. Unknown ids fall back to main.</summary>
    public string Resolve(HttpContext ctx)
    {
        var header = ctx.Request.Headers[Header].ToString();
        if (header.Length > 0 && Exists(header)) return header;
        return ctx.Request.Cookies.TryGetValue(Cookie, out var c) && Exists(c) ? c! : MainId;
    }

    // ------------------------------------------------------------ passwords and sessions

    public static string SessionCookie(string id) => $"dojo-session-{id}";

    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    const int Iterations = 210_000;
    static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    static bool VerifyPassword(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out var iter)) return false;
        var salt = Convert.FromBase64String(parts[2]);
        var want = Convert.FromBase64String(parts[3]);
        var got = Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, want.Length);
        return CryptographicOperations.FixedTimeEquals(got, want);
    }

    void ReadSessions()
    {
        try
        {
            if (!File.Exists(_sessionFile)) return;
            var saved = JsonSerializer.Deserialize<Dictionary<string, SessionShape>>(File.ReadAllText(_sessionFile), Json) ?? [];
            foreach (var (k, v) in saved) if (v.Expires > DateTime.UtcNow) _sessions[k] = (v.Profile, v.Expires);
        }
        catch (Exception e) when (e is JsonException or IOException) { }
    }
    sealed record SessionShape(string Profile, DateTime Expires);

    void WriteSessions()
    {
        Directory.CreateDirectory(_stateDir);
        var now = DateTime.UtcNow;
        foreach (var k in _sessions.Where(kv => kv.Value.Expires <= now).Select(kv => kv.Key).ToList()) _sessions.Remove(k);
        var tmp = _sessionFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_sessions.ToDictionary(kv => kv.Key, kv => new SessionShape(kv.Value.Profile, kv.Value.Expires)), Json));
        File.Move(tmp, _sessionFile, overwrite: true);
    }

    /// <summary>True when the request may use this profile: it has no password, or the request carries a live session for it.</summary>
    public bool Unlocked(HttpContext ctx, string id)
    {
        lock (_lock)
        {
            var entry = _list.FirstOrDefault(p => p.Id == id);
            if (entry is null) return false;
            if (entry.Password is null) return true;
            return ctx.Request.Cookies.TryGetValue(SessionCookie(id), out var token) && token is { Length: > 0 }
                && _sessions.TryGetValue(Hash(token), out var s) && s.Profile == id && s.Expires > DateTime.UtcNow;
        }
    }

    /// <summary>Checks the password and returns a new session token, or an error (with a pause after repeated misses).</summary>
    public (string? Token, string? Error) SignIn(string id, string? password)
    {
        lock (_lock)
        {
            var entry = _list.FirstOrDefault(p => p.Id == id);
            if (entry is null) return (null, "No such profile.");
            if (entry.Password is null) return (NewSession(id), null);
            if (_fails.TryGetValue(id, out var f) && f.Until > DateTime.UtcNow)
                return (null, $"Too many tries. Wait {Math.Ceiling((f.Until - DateTime.UtcNow).TotalSeconds)} seconds.");
            if (password is null || !VerifyPassword(password, entry.Password))
            {
                var fails = (_fails.TryGetValue(id, out var g) ? g.Fails : 0) + 1;
                _fails[id] = (fails, fails >= 5 ? DateTime.UtcNow.AddSeconds(Math.Min(300, 15 * (fails - 4))) : DateTime.MinValue);
                return (null, "That password is not right.");
            }
            _fails.Remove(id);
            return (NewSession(id), null);
        }
    }

    string NewSession(string id)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _sessions[Hash(token)] = (id, DateTime.UtcNow + SessionLife);
        WriteSessions();
        return token;
    }

    public void SignOut(HttpContext ctx, string id)
    {
        lock (_lock)
        {
            if (ctx.Request.Cookies.TryGetValue(SessionCookie(id), out var token) && token is { Length: > 0 } && _sessions.Remove(Hash(token)))
                WriteSessions();
        }
    }

    /// <summary>Sets, changes or (with an empty next) removes a profile's password. Needs the current one when there is one.</summary>
    public string? SetPassword(string id, string? current, string? next)
    {
        lock (_lock)
        {
            var i = _list.FindIndex(p => p.Id == id);
            if (i < 0) return "No such profile.";
            var entry = _list[i];
            if (entry.Password is not null && (current is null || !VerifyPassword(current, entry.Password))) return "The current password is not right.";
            if (!string.IsNullOrEmpty(next) && next.Length < 4) return "Use at least 4 characters.";
            if (next is { Length: > 200 }) return "That password is too long.";
            _list[i] = entry with { Password = string.IsNullOrEmpty(next) ? null : HashPassword(next) };
            // A new or removed password ends every other session for this profile.
            foreach (var k in _sessions.Where(kv => kv.Value.Profile == id).Select(kv => kv.Key).ToList()) _sessions.Remove(k);
            WriteSessions();
            Write();
            return null;
        }
    }

    public IReadOnlyList<View> Views(HttpContext ctx) =>
        List().Select(p => new View(p.Id, p.Name, p.Color, p.CreatedAt, p.Password is not null, !Unlocked(ctx, p.Id))).ToList();

    public ProgressSync Sync(string id)
    {
        lock (_lock)
        {
            if (!_syncs.TryGetValue(id, out var sync))
                _syncs[id] = sync = new ProgressSync(DirOf(id), _netlabs, _timers);
            return sync;
        }
    }

    public ProgressSync For(HttpContext ctx) => Sync(Resolve(ctx));

    /// <summary>A name is 1–40 printable characters; returns the cleaned name or an error.</summary>
    static (string? Name, string? Error) CleanName(string? name)
    {
        var n = Regex.Replace(name ?? "", @"\s+", " ").Trim();
        if (n.Length == 0) return (null, "Give the profile a name.");
        if (n.Length > 40) return (null, "Keep the name to 40 characters.");
        if (n.Any(char.IsControl)) return (null, "The name has a character that cannot be shown.");
        return (n, null);
    }

    public (Entry? Profile, string? Error) Create(string? name, string? color)
    {
        var (clean, error) = CleanName(name);
        if (clean is null) return (null, error);
        lock (_lock)
        {
            if (_list.Count >= 20) return (null, "This dojo already has 20 profiles. Remove one first.");
            if (_list.Any(p => p.Name.Equals(clean, StringComparison.OrdinalIgnoreCase))) return (null, $"There is already a profile called {clean}.");
            var slug = Regex.Replace(clean.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (slug.Length == 0) slug = "learner";
            if (slug.Length > 30) slug = slug[..30].TrimEnd('-');
            var id = slug;
            for (var i = 2; id == MainId || _list.Any(p => p.Id == id) || Directory.Exists(DirOf(id)); i++) id = $"{slug}-{i}";
            var entry = new Entry(id, clean, PickColor(color), DateTime.UtcNow.ToString("o"));
            Directory.CreateDirectory(DirOf(id));
            _list.Add(entry);
            Write();
            return (entry, null);
        }
    }

    string PickColor(string? color) =>
        color is not null && ColorPattern().IsMatch(color) ? color.ToLowerInvariant() : Colors[_list.Count % Colors.Length];

    public (Entry? Profile, string? Error) Update(string id, string? name, string? color)
    {
        lock (_lock)
        {
            var i = _list.FindIndex(p => p.Id == id);
            if (i < 0) return (null, "No such profile.");
            var entry = _list[i];
            if (name is not null)
            {
                var (clean, error) = CleanName(name);
                if (clean is null) return (null, error);
                if (_list.Any(p => p.Id != id && p.Name.Equals(clean, StringComparison.OrdinalIgnoreCase))) return (null, $"There is already a profile called {clean}.");
                entry = entry with { Name = clean };
            }
            if (color is not null)
            {
                if (!ColorPattern().IsMatch(color)) return (null, "A colour is #rrggbb.");
                entry = entry with { Color = color.ToLowerInvariant() };
            }
            _list[i] = entry;
            Write();
            return (entry, null);
        }
    }

    /// <summary>
    /// Takes a profile off the list. Its folder is moved to .state/profiles-removed/ (not deleted), so a mistake
    /// can be undone by hand. The main profile stays.
    /// </summary>
    public (string? Kept, string? Error) Remove(string id)
    {
        if (id == MainId) return (null, "The main profile stays. Reset its progress from Settings instead.");
        lock (_lock)
        {
            var i = _list.FindIndex(p => p.Id == id);
            if (i < 0) return (null, "No such profile.");
            if (_syncs.Remove(id, out var sync)) sync.Dispose();
            foreach (var k in _sessions.Where(kv => kv.Value.Profile == id).Select(kv => kv.Key).ToList()) _sessions.Remove(k);
            WriteSessions();
            _list.RemoveAt(i);
            Write();
            string? kept = null;
            var dir = DirOf(id);
            if (Directory.Exists(dir))
            {
                var bin = Path.Combine(_stateDir, "profiles-removed");
                Directory.CreateDirectory(bin);
                kept = Path.Combine(bin, $"{id}-{DateTime.Now:yyyyMMdd-HHmmss}");
                try { Directory.Move(dir, kept); }
                catch (IOException) { kept = dir; }   // left where it was; it is off the list either way
            }
            return (kept, null);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var s in _syncs.Values) s.Dispose();
            _syncs.Clear();
        }
    }

    // ------------------------------------------------------------ endpoints

    static readonly CookieOptions Pin = new() { Path = "/", SameSite = SameSiteMode.Lax, HttpOnly = false, MaxAge = TimeSpan.FromDays(3650), IsEssential = true };
    static readonly CookieOptions SessionOpts = new() { Path = "/", SameSite = SameSiteMode.Strict, HttpOnly = true, MaxAge = SessionLife, IsEssential = true };

    public sealed record ProfileBody(string? Name, string? Color, string? Password);
    public sealed record PasswordBody(string? Current, string? Next);
    public sealed record SignInBody(string? Password);

    /// <summary>Paths that read or write a learner's own data: refused (401) while that learner is signed out.</summary>
    static bool Personal(PathString path) =>
        path.StartsWithSegments("/api/progress") || path.StartsWithSegments("/api/profile") || path.StartsWithSegments("/api/sync");

    public static Profiles Map(WebApplication app, string stateDir, NetLabs? netlabs)
    {
        var profiles = new Profiles(stateDir, netlabs);
        app.Lifetime.ApplicationStopping.Register(profiles.Dispose);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        app.Use(async (ctx, next) =>
        {
            if (Personal(ctx.Request.Path) && profiles.Resolve(ctx) is var id && !profiles.Unlocked(ctx, id))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await ctx.Response.WriteAsJsonAsync(new { locked = true, profile = id, error = "Sign in to this profile first." }, json);
                return;
            }
            await next(ctx);
        });

        object Listing(HttpContext ctx) => new { current = profiles.Resolve(ctx), profiles = profiles.Views(ctx), colors = Colors };
        IResult Denied() => Results.Json(new { ok = false, locked = true, error = "Sign in to this profile first." }, json, statusCode: 401);

        app.MapGet("/api/profiles", (HttpContext ctx) => Results.Json(Listing(ctx), json));

        // New profile: optionally with a password, in which case this browser is signed in to it straight away.
        app.MapPost("/api/profiles", (ProfileBody body, HttpContext ctx) =>
        {
            if (!string.IsNullOrEmpty(body.Password) && body.Password.Length < 4) return Results.Json(new { ok = false, error = "Use at least 4 characters for the password." }, json);
            var (entry, error) = profiles.Create(body.Name, body.Color);
            if (entry is null) return Results.Json(new { ok = false, error }, json);
            if (!string.IsNullOrEmpty(body.Password))
            {
                profiles.SetPassword(entry.Id, null, body.Password);
                var (token, _) = profiles.SignIn(entry.Id, body.Password);
                if (token is not null) ctx.Response.Cookies.Append(SessionCookie(entry.Id), token, SessionOpts);
            }
            return Results.Json(new { ok = true, profile = entry.Id }, json);
        });

        app.MapPut("/api/profiles/{id}", (string id, ProfileBody body, HttpContext ctx) =>
        {
            if (!profiles.Unlocked(ctx, id)) return Denied();
            var (entry, error) = profiles.Update(id, body.Name, body.Color);
            return entry is null ? Results.Json(new { ok = false, error }, json) : Results.Json(new { ok = true }, json);
        });

        app.MapDelete("/api/profiles/{id}", (string id, HttpContext ctx) =>
        {
            if (!profiles.Unlocked(ctx, id)) return Denied();
            var wasCurrent = profiles.Resolve(ctx) == id;
            var (kept, error) = profiles.Remove(id);
            if (error is not null) return Results.Json(new { ok = false, error }, json);
            ctx.Response.Cookies.Delete(SessionCookie(id), new CookieOptions { Path = "/" });
            if (wasCurrent) ctx.Response.Cookies.Append(Cookie, MainId, Pin);
            return Results.Json(new { ok = true, kept }, json);
        });

        // Switch: pins the browser to a profile. The page reloads afterwards so every view reads the new learner.
        // A profile with a password needs it here unless this browser is already signed in to it.
        app.MapPost("/api/profiles/{id}/use", (string id, SignInBody? body, HttpContext ctx) =>
        {
            if (!profiles.Exists(id)) return Results.Json(new { ok = false, error = "No such profile." }, json);
            if (!profiles.Unlocked(ctx, id))
            {
                var (token, error) = profiles.SignIn(id, body?.Password);
                if (token is null) return Results.Json(new { ok = false, needsPassword = true, error = body?.Password is null ? null : error }, json);
                ctx.Response.Cookies.Append(SessionCookie(id), token, SessionOpts);
            }
            ctx.Response.Cookies.Append(Cookie, id, Pin);
            return Results.Json(new { ok = true }, json);
        });

        app.MapPost("/api/profiles/{id}/signout", (string id, HttpContext ctx) =>
        {
            profiles.SignOut(ctx, id);
            ctx.Response.Cookies.Delete(SessionCookie(id), new CookieOptions { Path = "/" });
            return Results.Json(new { ok = true }, json);
        });

        app.MapPut("/api/profiles/{id}/password", (string id, PasswordBody body, HttpContext ctx) =>
        {
            if (!profiles.Unlocked(ctx, id)) return Denied();
            if (profiles.SetPassword(id, body.Current, body.Next) is { } error) return Results.Json(new { ok = false, error }, json);
            // Setting a password ends old sessions, including this one: start a fresh one so this browser stays in.
            if (!string.IsNullOrEmpty(body.Next) && profiles.SignIn(id, body.Next).Token is { } token)
                ctx.Response.Cookies.Append(SessionCookie(id), token, SessionOpts);
            return Results.Json(new { ok = true }, json);
        });

        return profiles;
    }
}
