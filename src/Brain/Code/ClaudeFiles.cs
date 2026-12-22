using System.Text;
using System.Text.Json;
using Brain.Children;

namespace Brain.Code;

/// <summary>
/// Where Claude Code keeps what brain code reads, under its config folder, <c>$CLAUDE_CONFIG_DIR</c> or
/// <c>~/.claude</c>: a session's transcript, <c>projects/&lt;folder&gt;/&lt;session id&gt;.jsonl</c>, the folder named
/// for the directory the session runs in, the agents a session can start with, the files of <c>agents</c>, and each
/// claude that runs, <c>sessions/&lt;pid&gt;.json</c>, with the session id it runs and the start of its process. The
/// transcripts of the agents a session sent lie beside its own, as <see cref="Transcript"/> finds them.
/// </summary>
internal sealed class ClaudeFiles(string config)
{
    private const string Extension = ".jsonl";
    private const string ConfigVariable = "CLAUDE_CONFIG_DIR";
    private const string StateName = ".claude.json";

    /// <summary>Claude Code's config folder for the user whose home is <paramref name="userHome"/>.</summary>
    public static ClaudeFiles Of(string userHome)
    {
        var folder = Environment.GetEnvironmentVariable(ConfigVariable);
        if (string.IsNullOrEmpty(folder))
        {
            folder = Path.Combine(userHome, ".claude");
        }

        return new ClaudeFiles(folder);
    }

    /// <summary>
    /// The file Claude Code keeps its own state in, the login it runs on and the user's MCP servers among it:
    /// <c>.claude.json</c> in <paramref name="config"/>, its config folder, while CLAUDE_CONFIG_DIR is set, else in
    /// <paramref name="userHome"/>, the user's home.
    /// </summary>
    public static string StateFile(string userHome, string config)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ConfigVariable)))
        {
            return Path.Combine(userHome, StateName);
        }

        return Path.Combine(config, StateName);
    }

    /// <summary>True when <paramref name="id"/> is a session id, as Claude Code names them: a GUID.</summary>
    public static bool IsSessionId(string id) => Guid.TryParseExact(id, "D", out _);

    /// <summary>The transcript of the session <paramref name="id"/>, in whichever project folder holds it, or null when none does yet.</summary>
    public string? Session(string id)
    {
        var projects = Path.Combine(config, "projects");
        if (!IsSessionId(id) || !Directory.Exists(projects))
        {
            return null;
        }

        foreach (var folder in Directory.EnumerateDirectories(projects))
        {
            var transcript = Path.Combine(folder, id + Extension);
            if (File.Exists(transcript))
            {
                return transcript;
            }
        }

        return null;
    }

    /// <summary>The transcripts of the sessions that ran in <paramref name="folder"/>, newest first; a subagent's, which lies below a session's own folder, is none of them.</summary>
    public IReadOnlyList<FileInfo> Past(string folder)
    {
        var project = Path.Combine(config, "projects", ProjectName(folder));
        if (!Directory.Exists(project))
        {
            return [];
        }

        var files = new DirectoryInfo(project).EnumerateFiles("*" + Extension).Where(file => IsSessionId(Path.GetFileNameWithoutExtension(file.Name)));
        return [.. files.OrderByDescending(file => file.LastWriteTimeUtc)];
    }

    /// <summary>The name Claude Code gives the project folder of <paramref name="folder"/>: every character but a letter or a digit becomes a dash.</summary>
    private static string ProjectName(string folder)
    {
        var name = new StringBuilder(folder.Length);
        foreach (var character in folder)
        {
            name.Append(char.IsAsciiLetterOrDigit(character) ? character : '-');
        }

        return name.ToString();
    }

    /// <summary>
    /// True when a claude other than the process <paramref name="except"/> runs the session <paramref name="id"/>, as the
    /// copy in a terminal does until the user closes it: its <c>sessions/&lt;pid&gt;.json</c> names the session, and its
    /// process is alive and, when the file says when it started, the same process.
    /// </summary>
    // navarone: 0000230
    public bool RunsElsewhere(string id, int? except)
    {
        var sessions = Path.Combine(config, "sessions");
        if (!Directory.Exists(sessions))
        {
            return false;
        }

        foreach (var file in Directory.EnumerateFiles(sessions, "*.json"))
        {
            if (Running(file) is not { } running)
            {
                continue;
            }

            if (running.Session != id || running.Pid == except)
            {
                continue;
            }

            if (IsAlive(running))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A claude's process and session as its <c>sessions</c> file says them, or null for a file that says neither.</summary>
    private static RunningClaude? Running(string file)
    {
        string json;
        try
        {
            json = File.ReadAllText(file);
        }
        catch (IOException)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!root.TryGetProperty("pid", out var pid) || !pid.TryGetInt32(out var number))
            {
                return null;
            }

            if (!root.TryGetProperty("sessionId", out var session) || session.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string? start = null;
            if (root.TryGetProperty("procStart", out var started) && started.ValueKind == JsonValueKind.String)
            {
                start = started.GetString();
            }

            return new RunningClaude(number, session.GetString()!, start);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// True while the claude's process runs: its pid is alive and, when its file says its start, started then. Claude Code
    /// writes that start as Linux's <c>/proc</c> counts it, so it is compared only where the start is read from there.
    /// </summary>
    private static bool IsAlive(RunningClaude running)
    {
        var start = ProcessTree.StartOf(running.Pid);
        if (start is null)
        {
            return false;
        }

        if (running.Start is null || !ProcessTree.ReadsProc)
        {
            return true;
        }

        return string.Equals(start, running.Start, StringComparison.Ordinal);
    }

    /// <summary>A claude that runs: its pid, the session it runs and the start of its process, when its file says it.</summary>
    private sealed record RunningClaude(int Pid, string Session, string? Start);

    /// <summary>The name of each agent file of Claude Code's agents folder, sorted.</summary>
    public IReadOnlyList<string> AgentNames()
    {
        var agents = Path.Combine(config, "agents");
        if (!Directory.Exists(agents))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(agents, "*.md").Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal)];
    }
}
