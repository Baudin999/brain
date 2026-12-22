using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Brain.Children;
using Brain.Code;

namespace Brain.Usage;

/// <summary>
/// The record of what every session of the user on this machine used, kept in the data repo's <c>usage/</c> as plain
/// text: one JSON line per session, in a file for the month the session started, such as
/// <c>sessions-2026-12.jsonl</c>. A line holds numbers only, never a word of the session: its account, its project, its
/// id, when it started, when its transcripts were last written, and per agent its kind, its models and its usage. The
/// transcripts Claude Code keeps are its source, every session in its projects folder, the user's terminal sessions and
/// brain code's alike, and each agent a session sent counts in that session. <see cref="Refresh"/> reads again only a
/// session whose transcripts were written since its line, and its new line takes the old one's place, so a session is
/// one line and its latest totals win. A session whose transcripts Claude Code pruned keeps its line, so the record
/// holds what the transcripts no longer do.
/// </summary>
internal sealed class SessionRecords(string home, string transcripts)
{
    private const string Prefix = "sessions-";
    private const string Extension = ".jsonl";
    private const string MonthFormat = "yyyy-MM";
    private const string Owner = "session-owner";

    /// <summary>How many lines a transcript may begin with before it has named its owner, its folder and its start.</summary>
    private const int HeadLines = 50;

    /// <summary>A line as a person reads it: a non-ASCII letter of a path stays itself instead of a \u escape.</summary>
    private static readonly JsonTypeInfo<SessionRecord> Line =
        new SessionRecordJson(new JsonSerializerOptions(SessionRecordJson.Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).SessionRecord;

    /// <summary>Where a worktree of a project lies inside it, so a session that ran in one counts in its project.</summary>
    private static readonly string Worktrees = string.Join(Path.DirectorySeparatorChar, string.Empty, ".claude", "worktrees", string.Empty);

    private readonly Lock gate = new();

    /// <summary>True for a file of the record, <c>sessions-2026-12.jsonl</c>, which is no file of the usage log.</summary>
    public static bool Holds(string path) => Path.GetFileName(path).StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// Brings the record up to date with the transcripts and returns every session it holds. Each session whose
    /// transcripts changed since its line is read again whole, and only the months whose lines changed are written.
    /// </summary>
    // navarone: 0000278
    public IReadOnlyList<SessionRecord> Refresh()
    {
        lock (gate)
        {
            var record = Read();
            var touched = new HashSet<string>(StringComparer.Ordinal);
            foreach (var transcript in Transcripts())
            {
                var session = Path.GetFileNameWithoutExtension(transcript);
                var written = Written(transcript);
                if (record.Sessions.TryGetValue(session, out var known))
                {
                    if (known.Written == written)
                    {
                        continue;
                    }

                    touched.Add(Month(known));
                }

                var line = Tally(session, transcript, written);
                record.Sessions[session] = line;
                touched.Add(Month(line));
            }

            foreach (var month in touched.Order(StringComparer.Ordinal))
            {
                Write(month, record);
            }

            return [.. record.Sessions.Values];
        }
    }

    private string Folder => Path.Combine(home, UsageLog.Dir);

    /// <summary>Every line the record holds, by session, and the lines that do not read, by month, kept as they are.</summary>
    private Kept Read()
    {
        var kept = new Kept(new Dictionary<string, SessionRecord>(StringComparer.Ordinal), new Dictionary<string, List<string>>(StringComparer.Ordinal));
        if (!Directory.Exists(Folder))
        {
            return kept;
        }

        foreach (var path in Directory.EnumerateFiles(Folder, Prefix + "*" + Extension).Order(StringComparer.Ordinal))
        {
            foreach (var text in File.ReadLines(path).Where(text => text.Length > 0))
            {
                var line = Parse(text);
                if (line is null)
                {
                    var month = Path.GetFileNameWithoutExtension(path)[Prefix.Length..];
                    kept.Unreadable.TryAdd(month, []);
                    kept.Unreadable[month].Add(text);
                    continue;
                }

                if (kept.Sessions.TryGetValue(line.Session, out var other) && other.Written >= line.Written)
                {
                    continue;
                }

                kept.Sessions[line.Session] = line;
            }
        }

        return kept;
    }

    /// <summary>Writes the file of <paramref name="month"/> whole: its sessions in the order they started, then each line of it that did not read.</summary>
    private void Write(string month, Kept record)
    {
        if (!Directory.Exists(home))
        {
            return;
        }

        var text = new StringBuilder();
        var sessions = record.Sessions.Values.Where(line => Month(line) == month).OrderBy(line => line.Started).ThenBy(line => line.Session, StringComparer.Ordinal);
        foreach (var line in sessions)
        {
            text.Append(JsonSerializer.Serialize(line, Line)).Append('\n');
        }

        if (record.Unreadable.TryGetValue(month, out var unreadable))
        {
            foreach (var line in unreadable)
            {
                text.Append(line).Append('\n');
            }
        }

        Directory.CreateDirectory(Folder);
        AtomicFile.Write(Path.Combine(Folder, Prefix + month + Extension), text.ToString());
    }

    /// <summary>The transcript of each session in the projects folder; an agent's, below its session's own folder, is none of them.</summary>
    private IEnumerable<string> Transcripts()
    {
        if (!Directory.Exists(transcripts))
        {
            yield break;
        }

        foreach (var folder in Directory.EnumerateDirectories(transcripts).Order(StringComparer.Ordinal))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension).Order(StringComparer.Ordinal))
            {
                if (ClaudeFiles.IsSessionId(Path.GetFileNameWithoutExtension(file)))
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>When the session's transcripts were last written, its own or an agent's it sent, in unix milliseconds.</summary>
    private static long Written(string transcript)
    {
        var newest = File.GetLastWriteTimeUtc(transcript);
        var agents = Path.Combine(Path.ChangeExtension(transcript, null), "subagents");
        if (Directory.Exists(agents))
        {
            foreach (var file in Directory.EnumerateFiles(agents, "*" + Extension))
            {
                var written = File.GetLastWriteTimeUtc(file);
                if (written > newest)
                {
                    newest = written;
                }
            }
        }

        return new DateTimeOffset(newest).ToUnixTimeMilliseconds();
    }

    /// <summary>The line of the session <paramref name="session"/>: its head, and each agent's share as brain code's statistics count it.</summary>
    private static SessionRecord Tally(string session, string transcript, long written)
    {
        var head = Head(transcript);
        var stats = new SessionStats().Of(new Transcript(transcript), SessionStats.Open, null);
        var agents = new List<AgentRecord>();
        foreach (var agent in stats.Agents)
        {
            agents.Add(new AgentRecord(agent.Kind, agent.Models, agent.Usage));
        }

        var started = head.Started ?? DateTimeOffset.FromUnixTimeMilliseconds(written);
        var project = ProjectOf(head.Cwd, transcript);
        return new SessionRecord(session, head.Account, head.Organization, project, started, written, agents);
    }

    /// <summary>
    /// What a transcript's first lines say: the account and organization of its <c>session-owner</c> line, the folder it
    /// ran in and when its first line was written. Each is empty or null when the head does not say it.
    /// </summary>
    private static SessionHead Head(string transcript)
    {
        var head = new SessionHead(string.Empty, string.Empty, string.Empty, null);
        foreach (var text in File.ReadLines(transcript).Take(HeadLines))
        {
            head = Read(head, text);
        }

        return head;
    }

    /// <summary><paramref name="head"/> with what the line <paramref name="text"/> adds to it; a field already known stays.</summary>
    private static SessionHead Read(SessionHead head, string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            return head;
        }

        using (document)
        {
            var root = document.RootElement;
            if (head.Account.Length == 0 && ClaudeStream.Text(root, "type") == Owner)
            {
                head = head with { Account = ClaudeStream.Text(root, "accountUuid"), Organization = ClaudeStream.Text(root, "organizationUuid") };
            }

            if (head.Cwd.Length == 0)
            {
                head = head with { Cwd = ClaudeStream.Text(root, "cwd") };
            }

            if (head.Started is null)
            {
                head = head with { Started = Stamp(root) };
            }

            return head;
        }
    }

    /// <summary>When the line <paramref name="root"/> says it was written, or null when it names no time.</summary>
    private static DateTimeOffset? Stamp(JsonElement root)
    {
        var stamp = ClaudeStream.Text(root, "timestamp");
        if (DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
        {
            return at;
        }

        return null;
    }

    /// <summary>The project a session ran in: the folder it names, the project itself for one of its worktrees, or Claude Code's name of the folder when it names none.</summary>
    private static string ProjectOf(string cwd, string transcript)
    {
        if (cwd.Length == 0)
        {
            return Path.GetFileName(Path.GetDirectoryName(transcript)) ?? string.Empty;
        }

        var worktree = cwd.IndexOf(Worktrees, StringComparison.Ordinal);
        if (worktree > 0)
        {
            return cwd[..worktree];
        }

        return cwd;
    }

    /// <summary>The month whose file holds <paramref name="line"/>: the month its session started, in UTC.</summary>
    private static string Month(SessionRecord line) => line.Started.UtcDateTime.ToString(MonthFormat, CultureInfo.InvariantCulture);

    /// <summary>The line <paramref name="text"/> says, or null for one that is no JSON, misses a field or names no session.</summary>
    private static SessionRecord? Parse(string text)
    {
        SessionRecord? line;
        try
        {
            line = JsonSerializer.Deserialize(text, Line);
        }
        catch (JsonException)
        {
            return null;
        }

        if (line is not { Session.Length: > 0 })
        {
            return null;
        }

        return line;
    }

    /// <summary>The record as read: each session's line, and the lines that do not read, by month.</summary>
    private sealed record Kept(Dictionary<string, SessionRecord> Sessions, Dictionary<string, List<string>> Unreadable);

    /// <summary>What a transcript's head says: the account and organization that own it, its folder and its first time.</summary>
    private sealed record SessionHead(string Account, string Organization, string Cwd, DateTimeOffset? Started);
}

/// <summary>
/// One line of the record: a session's id, the Anthropic login that ran it, its account and organization, the folder of
/// its project, when it started, when its transcripts were last written in unix milliseconds, and each agent's share,
/// the open agent first.
/// </summary>
internal sealed record SessionRecord(
    string Session,
    string AccountUuid,
    string OrganizationUuid,
    string Project,
    DateTimeOffset Started,
    long Written,
    IReadOnlyList<AgentRecord> Agents)
{
    /// <summary>The login that ran the session, its account and organization as one id; a colon alone when the transcript named none.</summary>
    [JsonIgnore]
    public string Account => LoginOf(AccountUuid, OrganizationUuid);

    /// <summary>The id of the login of <paramref name="account"/> in <paramref name="organization"/>.</summary>
    public static string LoginOf(string account, string organization) => account + ":" + organization;
}

/// <summary>An agent's share of a session: its kind, <c>open</c> for the open agent, the models it ran on and its usage.</summary>
internal sealed record AgentRecord(string Kind, IReadOnlyList<string> Models, CodeUsage Usage);

/// <summary>The JSON of a line of the record, generated at build time. A line that misses a field, or holds null where the record holds none, does not read.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(SessionRecord))]
internal sealed partial class SessionRecordJson : JsonSerializerContext;
