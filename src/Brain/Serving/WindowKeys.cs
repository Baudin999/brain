using System.Security.Cryptography;
using System.Text;

namespace Brain.Serving;

/// <summary>
/// Who may use brain's window API. <c>brain serve</c> opens each window with a launch code, which only a launch file of
/// the user's holds. The window trades the code once for a session token it keeps in memory only, and sends the token in
/// a header with every call. A code works once, within a minute. A second try at a spent code closes every session and
/// the window says so, and a new session can answer only once it is <see cref="Arming"/> old. That catches a careless
/// race for a code; a process of the user's own account can read the launch file, so it is no protection against one.
/// There is one window of each <see cref="WindowApp"/>: a window that trades its code closes every other of its app,
/// and <see cref="CloseAll"/> closes them all. <see cref="Move"/> instead hands every window on to brain serve's
/// successor, which <see cref="Admit"/>s the code its predecessor handed it. <see cref="Ask"/> has every window of brain
/// ui ask its sources again.
/// </summary>
internal sealed class WindowKeys(TimeProvider time)
{
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Arming = TimeSpan.FromSeconds(2);

    private const int SecretBytes = 32;

    private readonly Lock gate = new();
    /// <summary>Each launch code's hash not yet traded, with when it was issued and the app whose window it opens.</summary>
    private readonly Dictionary<string, (DateTimeOffset Issued, WindowApp App)> codes = new(StringComparer.Ordinal);
    private readonly HashSet<string> spent = new(StringComparer.Ordinal);

    /// <summary>Each open session's token hash, with when it may answer and the app of its window.</summary>
    private readonly Dictionary<string, (DateTimeOffset Armed, WindowApp App)> sessions = new(StringComparer.Ordinal);

    /// <summary>The token hashes of sessions closed so their windows close, as against those an alarm ended.</summary>
    private readonly HashSet<string> closed = new(StringComparer.Ordinal);

    /// <summary>The token hashes of sessions handed on to the successor, each with the launch URL its window goes to.</summary>
    private readonly Dictionary<string, string> moved = new(StringComparer.Ordinal);

    /// <summary>The token hashes of brain ui's sessions told to ask their sources again, until their streams say so.</summary>
    private readonly HashSet<string> asked = new(StringComparer.Ordinal);

    private bool alarmed;

    /// <summary>True since a spent code was tried, until a window opens with a fresh one.</summary>
    public bool Alarmed
    {
        get
        {
            lock (gate)
            {
                return alarmed;
            }
        }
    }

    /// <summary>
    /// A fresh launch code for a new window of <paramref name="app"/>. Every code of that app not yet used is retired and
    /// spent, so a later try at one raises the alarm: one window of an app opens at a time.
    /// </summary>
    public string Issue(WindowApp app)
    {
        var code = Secret();
        Admit(code, app);
        return code;
    }

    /// <summary>
    /// Takes <paramref name="code"/>, one brain serve's predecessor handed it, as a launch code for a window of
    /// <paramref name="app"/> issued now.
    /// </summary>
    public void Admit(string code, WindowApp app)
    {
        lock (gate)
        {
            var retired = codes.Where(issued => issued.Value.App == app).Select(issued => issued.Key).ToList();
            foreach (var old in retired)
            {
                codes.Remove(old);
                spent.Add(old);
            }

            codes[Hash(code)] = (time.GetUtcNow(), app);
        }
    }

    /// <summary>The apps whose window has an open session.</summary>
    public IReadOnlyList<WindowApp> Open()
    {
        lock (gate)
        {
            return [.. sessions.Values.Select(session => session.App).Distinct()];
        }
    }

    /// <summary>
    /// Ends every session so its window goes to the launch URL of brain serve's successor that <paramref name="urls"/>
    /// names for its app. A session whose app has no URL is closed.
    /// </summary>
    public void Move(IReadOnlyDictionary<WindowApp, string> urls)
    {
        lock (gate)
        {
            foreach (var (hash, session) in sessions)
            {
                if (urls.TryGetValue(session.App, out var url))
                {
                    moved[hash] = url;
                }
                else
                {
                    closed.Add(hash);
                }

                asked.Remove(hash);
            }

            sessions.Clear();
        }
    }

    /// <summary>The URL the window of <paramref name="token"/> goes to, once its session was handed on; else null.</summary>
    public string? MovedTo(string token)
    {
        lock (gate)
        {
            return moved.GetValueOrDefault(Hash(token));
        }
    }

    /// <summary>Tells every window of brain ui to ask its sources again, and returns how many there are.</summary>
    public int Ask()
    {
        lock (gate)
        {
            var ui = sessions.Where(session => session.Value.App == WindowApp.Ui).Select(session => session.Key).ToList();
            asked.UnionWith(ui);
            return ui.Count;
        }
    }

    /// <summary>True once, for a window told to ask its sources again since its stream last looked.</summary>
    public bool TakeAsk(string token)
    {
        lock (gate)
        {
            return asked.Remove(Hash(token));
        }
    }

    /// <summary>
    /// Trades a launch code for a session token, once, and closes every other session of the code's app, so the window
    /// it opens is the only one of its app. A spent code closes every session with an alarm; null refuses.
    /// </summary>
    public string? Exchange(string code)
    {
        var key = Hash(code);
        lock (gate)
        {
            if (codes.Remove(key, out var issued))
            {
                spent.Add(key);
                if (time.GetUtcNow() - issued.Issued > CodeLife)
                {
                    return null;
                }

                CloseSessions(issued.App);
                var token = Secret();
                sessions[Hash(token)] = (time.GetUtcNow() + Arming, issued.App);
                alarmed = false;
                return token;
            }

            if (spent.Contains(key))
            {
                alarmed = true;
                sessions.Clear();
                asked.Clear();
            }

            return null;
        }
    }

    /// <summary>Closes every session, so each window closes itself; brain serve does this before it stops.</summary>
    public void CloseAll()
    {
        lock (gate)
        {
            CloseSessions();
        }
    }

    /// <summary>True for a token of an open session.</summary>
    public bool Knows(string? token)
    {
        if (token is null)
        {
            return false;
        }

        lock (gate)
        {
            return sessions.ContainsKey(Hash(token));
        }
    }

    /// <summary>True for a token whose session was closed so that its window closes.</summary>
    public bool Closed(string token)
    {
        lock (gate)
        {
            return closed.Contains(Hash(token));
        }
    }

    /// <summary>True once the token's session may answer a write.</summary>
    public bool Armed(string token)
    {
        lock (gate)
        {
            return sessions.TryGetValue(Hash(token), out var session) && time.GetUtcNow() >= session.Armed;
        }
    }

    private void CloseSessions()
    {
        closed.UnionWith(sessions.Keys);
        sessions.Clear();
        asked.Clear();
    }

    private void CloseSessions(WindowApp app)
    {
        var ofApp = sessions.Where(session => session.Value.App == app).Select(session => session.Key).ToList();
        foreach (var hash in ofApp)
        {
            sessions.Remove(hash);
            closed.Add(hash);
            asked.Remove(hash);
        }
    }

    private static string Secret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SecretBytes));

    /// <summary>Codes and tokens are kept by hash, so a lookup takes no time that depends on how much of a guess matched.</summary>
    private static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
