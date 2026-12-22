using Brain.Usage;

namespace Brain.Tests;

/// <summary>
/// The record of every session's usage in the data repo's usage/: one line per session in the file of the month it
/// started, numbers only, read from every transcript Claude Code keeps, the latest totals winning, a pruned session
/// kept; and the overview that sums it per project and for me and my AI, filtered by the login.
/// </summary>
public sealed class SessionRecordTests : IDisposable
{
    private const string Personal = "aaaaaaaa-1111-4111-8111-111111111111";
    private const string Work = "bbbbbbbb-2222-4222-8222-222222222222";
    private const string Org = "cccccccc-3333-4333-8333-333333333333";

    private readonly TempBrain brain = new();

    public void Dispose() => brain.Dispose();

    private string Folder => Path.Combine(brain.Home, "usage");

    private static string Owner(string account) =>
        $$"""{"type":"session-owner","accountUuid":"{{account}}","organizationUuid":"{{Org}}","via":"login","sessionId":"x"}""";

    private static string Prompt(string cwd, string at) =>
        $$$"""{"type":"user","cwd":"{{{cwd}}}","timestamp":"{{{at}}}","message":{"role":"user","content":"secret words"}}""";

    private static string Message(string id, int output, string at) =>
        $$$"""{"type":"assistant","timestamp":"{{{at}}}","message":{"id":"{{{id}}}","model":"claude-opus-5-5","usage":{"input_tokens":10,"output_tokens":{{{output}}},"cache_creation_input_tokens":100,"cache_read_input_tokens":890},"content":[{"type":"text","text":"secret answer"}]}}""";

    /// <summary>Writes a session's transcript in Claude Code's folder for <paramref name="cwd"/> and returns its path.</summary>
    private string Session(string id, string account, string cwd, string at, params string[] more)
    {
        var folder = Path.Combine(brain.Transcripts, cwd.Replace('/', '-'));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, id + ".jsonl");
        File.WriteAllLines(path, [Owner(account), Prompt(cwd, at), .. more]);
        return path;
    }

    private static void Builder(string transcript, string at)
    {
        var agents = Path.Combine(Path.ChangeExtension(transcript, null), "subagents");
        Directory.CreateDirectory(agents);
        File.WriteAllLines(Path.Combine(agents, "agent-b1.jsonl"), [Message("b1", 20, at)]);
        File.WriteAllText(Path.Combine(agents, "agent-b1.meta.json"), """{"agentType":"builder","description":"build it","toolUseId":"toolu_1","finished":true}""");
    }

    private SessionRecords Records() => new(brain.Home, brain.Transcripts);

    [Fact]
    public void EachSessionIsOneLineOfNumbersInTheFileOfTheMonthItStartedWithItsAgentsAndItsProject()
    {
        var first = Session("11111111-0000-4000-8000-000000000001", Personal, "/home/u/Projects/lens", "2026-11-30T23:00:00Z", Message("m1", 50, "2026-11-30T23:00:05Z"));
        Builder(first, "2026-11-30T23:01:00Z");
        Session("11111111-0000-4000-8000-000000000002", Work, "/home/u/Projects/lens/.claude/worktrees/dial", "2026-12-02T09:00:00Z", Message("m2", 7, "2026-12-02T09:00:05Z"));

        var records = Records().Refresh();

        Assert.Equal(["sessions-2026-11.jsonl", "sessions-2026-12.jsonl"], Directory.GetFiles(Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var november = File.ReadAllLines(Path.Combine(Folder, "sessions-2026-11.jsonl"));
        var line = Assert.Single(november);
        Assert.DoesNotContain("secret", line, StringComparison.Ordinal);
        Assert.Contains($"\"accountUuid\":\"{Personal}\"", line, StringComparison.Ordinal);
        var session = records.Single(one => one.Session.EndsWith('1'));
        Assert.Equal(["open", "builder"], session.Agents.Select(agent => agent.Kind));
        Assert.Equal((50L, 20L), (session.Agents[0].Usage.Output, session.Agents[1].Usage.Output));
        Assert.All(records, one => Assert.Equal("/home/u/Projects/lens", one.Project));
    }

    [Fact]
    public void TheLatestTotalsOfASessionWinAndASessionWhoseTranscriptWasPrunedKeepsItsLine()
    {
        var id = "22222222-0000-4000-8000-000000000001";
        var path = Session(id, Personal, "/home/u/p", "2026-12-01T10:00:00Z", Message("m1", 5, "2026-12-01T10:00:05Z"));
        var kept = Session("22222222-0000-4000-8000-000000000002", Personal, "/home/u/p", "2026-12-01T11:00:00Z", Message("m2", 3, "2026-12-01T11:00:05Z"));
        Records().Refresh();

        File.AppendAllLines(path, [Message("m3", 40, "2026-12-01T10:30:00Z")]);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
        File.Delete(kept);
        var records = Records().Refresh();

        Assert.Equal(2, File.ReadAllLines(Path.Combine(Folder, "sessions-2026-12.jsonl")).Length);
        Assert.Equal(45L, records.Single(one => one.Session == id).Agents[0].Usage.Output);
        Assert.Contains(records, one => one.Session.EndsWith('2'));
    }

    [Fact]
    public void ALineThatDoesNotReadStaysWhenItsMonthIsWrittenAgainAndTheUsageLogLeavesTheRecordAlone()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "sessions-2026-12.jsonl"), "not a line\n{\"session\":\"half\",\"agents\":null}\n");
        Session("33333333-0000-4000-8000-000000000001", Personal, "/home/u/p", "2026-12-03T10:00:00Z", Message("m1", 5, "2026-12-03T10:00:05Z"));

        Records().Refresh();

        var lines = File.ReadAllLines(Path.Combine(Folder, "sessions-2026-12.jsonl"));
        Assert.Equal(3, lines.Length);
        Assert.Equal(["not a line", """{"session":"half","agents":null}"""], lines[1..]);
        Assert.Equal(0, UsageLog.Read(brain.Home).Unreadable);
    }

    [Fact]
    public void TheOverviewSumsEveryProjectAndEachProjectsSessionsAndTheAccountFiltersEveryLevel()
    {
        Session("44444444-0000-4000-8000-000000000001", Personal, "/home/u/lens", "2026-12-01T10:00:00Z", Message("m1", 5, "2026-12-01T10:00:05Z"));
        Session("44444444-0000-4000-8000-000000000002", Work, "/home/u/lens", "2026-12-02T10:00:00Z", Message("m2", 7, "2026-12-02T10:00:05Z"));
        Session("44444444-0000-4000-8000-000000000003", Work, "/home/u/dial", "2026-12-03T10:00:00Z", Message("m3", 11, "2026-12-03T10:00:05Z"));
        var records = Records().Refresh();
        var login = new ClaudeLogin(SessionRecord.LoginOf(Personal, Org), "me@example.com");

        var all = UsageOverview.Of(records, null, login);
        var work = UsageOverview.Of(records, SessionRecord.LoginOf(Work, Org), login);

        Assert.Equal(["me@example.com", "bbbbbbbb"], all.Accounts.Select(account => account.Name));
        Assert.Equal((23L, 3), (all.Total.Usage.Output, all.Total.Sessions));
        Assert.Equal(["dial", "lens"], all.Projects.Select(project => project.Name));
        Assert.Equal([7L, 5L], all.Projects[1].Sessions.Select(session => session.Usage.Output));
        Assert.Equal("open agent", Assert.Single(all.Total.Kinds).Name);
        Assert.Equal((18L, 2), (work.Total.Usage.Output, work.Total.Sessions));
        Assert.Equal(7L, Assert.Single(work.Projects[1].Sessions).Usage.Output);
    }

    [Fact]
    public void TheLoginInUseIsReadFromClaudesFileAndAMissingOneNamesNone()
    {
        var path = Path.Combine(brain.Root, ".claude.json");
        Assert.Null(ClaudeLogin.Of(path));

        File.WriteAllText(path, $$$"""{"oauthAccount":{"accountUuid":"{{{Personal}}}","organizationUuid":"{{{Org}}}","emailAddress":"me@example.com"}}""");

        Assert.Equal(new ClaudeLogin(SessionRecord.LoginOf(Personal, Org), "me@example.com"), ClaudeLogin.Of(path));
    }
}
