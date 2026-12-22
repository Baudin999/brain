using System.Globalization;
using System.Text.Json.Serialization;
using Brain.Code;

namespace Brain.Usage;

/// <summary>
/// What brain costs, summed from the record of every session with <see cref="CodeUsage.Plus"/>: me and my AI, every
/// session of the user on this machine, and each project, a collection of sessions, with its sessions newest first. The
/// account is a filter over every level: <paramref name="Account"/> is the login shown, or null for all of them, and
/// <paramref name="Accounts"/> every login the record holds. A level's agents are summed by kind. It holds figures
/// only: no price of a token is known here.
/// </summary>
/// <param name="Accounts">Every login the record holds, the one in use now first.</param>
/// <param name="Account">The login shown, or null for all of them.</param>
/// <param name="Total">Me and my AI: every session shown.</param>
/// <param name="Projects">Each project with a session shown, the one with the newest session first.</param>
internal sealed record UsageOverview(IReadOnlyList<UsageAccount> Accounts, string? Account, UsageSum Total, IReadOnlyList<UsageProject> Projects)
{
    /// <summary>How many characters of an account's id name it when no login names it.</summary>
    private const int ShortId = 8;

    /// <summary>The kinds of agent a level is summed by, in the order it lists them, and what each is called there.</summary>
    private static readonly (string Kind, string Name)[] Kinds =
    [
        (SessionStats.Open, "open agent"),
        (CodeSent.Builder, "builder"),
        (CodeSent.Validator, "validator"),
        (CodeSent.Ready, "readiness check"),
        (CodeSent.Other, "other agent"),
    ];

    /// <summary>The overview of <paramref name="records"/> for the login <paramref name="account"/>, or for all of them when it is null; <paramref name="login"/> names the login in use now.</summary>
    // navarone: 0000279
    public static UsageOverview Of(IReadOnlyList<SessionRecord> records, string? account, ClaudeLogin? login)
    {
        var accounts = Logins(records, login);
        var names = accounts.ToDictionary(one => one.Id, one => one.Name, StringComparer.Ordinal);
        var shown = new List<SessionRecord>();
        foreach (var record in records)
        {
            if (account is not null && record.Account != account)
            {
                continue;
            }

            shown.Add(record);
        }

        var projects = new List<UsageProject>();
        foreach (var project in shown.GroupBy(record => record.Project, StringComparer.Ordinal))
        {
            var sessions = project.OrderByDescending(record => record.Started).ToList();
            var views = sessions.Select(record => UsageSession.Of(record, names[record.Account])).ToList();
            projects.Add(new UsageProject(project.Key, NameOf(project.Key), Sum(sessions), views));
        }

        var newestFirst = projects.OrderByDescending(project => project.Sessions[0].Started).ToList();
        return new UsageOverview(accounts, account, Sum(shown), newestFirst);
    }

    /// <summary>Every login the record holds, the one in use now first and named by its email, every other by the start of its account's id.</summary>
    private static List<UsageAccount> Logins(IReadOnlyList<SessionRecord> records, ClaudeLogin? login)
    {
        var accounts = new List<UsageAccount>();
        foreach (var record in records.DistinctBy(record => record.Account, StringComparer.Ordinal))
        {
            if (login is not null && record.Account == login.Account)
            {
                accounts.Add(new UsageAccount(record.Account, login.Name, Current: true));
                continue;
            }

            accounts.Add(new UsageAccount(record.Account, ShortName(record.AccountUuid), Current: false));
        }

        return [.. accounts.OrderByDescending(one => one.Current).ThenBy(one => one.Name, StringComparer.Ordinal)];
    }

    private static string ShortName(string account)
    {
        if (account.Length == 0)
        {
            return "no account named";
        }

        return string.Concat(account.Take(ShortId));
    }

    /// <summary>The name a project is shown by: the last folder of its path.</summary>
    private static string NameOf(string project)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(project));
        if (name.Length == 0)
        {
            return project;
        }

        return name;
    }

    /// <summary><paramref name="sessions"/> summed: their usage, how many they are, and their agents by kind.</summary>
    private static UsageSum Sum(List<SessionRecord> sessions)
    {
        var total = CodeUsage.None;
        var kinds = new Dictionary<string, KindSum>(StringComparer.Ordinal);
        foreach (var agent in sessions.SelectMany(session => session.Agents))
        {
            total = total.Plus(agent.Usage);
            var known = Kinds.Any(one => one.Kind == agent.Kind);
            var kind = known ? agent.Kind : CodeSent.Other;
            kinds.TryAdd(kind, new KindSum());
            kinds[kind].Add(agent);
        }

        var rows = new List<CodeAgentUsage>();
        foreach (var (kind, name) in Kinds)
        {
            if (kinds.TryGetValue(kind, out var sum))
            {
                rows.Add(sum.Row(kind, name));
            }
        }

        return new UsageSum(total, sessions.Count, rows);
    }

    /// <summary>Adds to <paramref name="models"/> each of <paramref name="more"/> it does not hold yet, in the order they first ran.</summary>
    public static void Join(List<string> models, IReadOnlyList<string> more)
    {
        foreach (var model in more)
        {
            if (!models.Contains(model))
            {
                models.Add(model);
            }
        }
    }

    /// <summary>The agents of one kind as they add up: their usage, how many they are and the models they ran on.</summary>
    private sealed class KindSum
    {
        private readonly List<string> models = [];
        private CodeUsage usage = CodeUsage.None;
        private int count;

        public void Add(AgentRecord agent)
        {
            usage = usage.Plus(agent.Usage);
            count++;
            UsageOverview.Join(models, agent.Models);
        }

        /// <summary>The kind as a row of agents: its name, and how many agents it holds as its detail.</summary>
        public CodeAgentUsage Row(string kind, string name)
        {
            var agents = count.ToString(CultureInfo.InvariantCulture) + " agents";
            if (count == 1)
            {
                agents = "1 agent";
            }

            return new CodeAgentUsage(name, kind, agents, null, models, usage);
        }
    }
}

/// <summary>A login the record holds: its id, its name, and whether Claude Code runs on it now.</summary>
internal sealed record UsageAccount(string Id, string Name, bool Current);

/// <summary>A level's totals: its usage, how many sessions it holds and its agents summed by kind.</summary>
internal sealed record UsageSum(CodeUsage Usage, int Sessions, IReadOnlyList<CodeAgentUsage> Kinds);

/// <summary>A project: the folder its sessions ran in, the name it is shown by, its totals and its sessions, newest first.</summary>
internal sealed record UsageProject(string Path, string Name, UsageSum Total, IReadOnlyList<UsageSession> Sessions);

/// <summary>A session of a project: its id, the name of the login that ran it, when it started, its usage and the models its agents ran on.</summary>
internal sealed record UsageSession(string Id, string Account, DateTimeOffset Started, CodeUsage Usage, IReadOnlyList<string> Models)
{
    public static UsageSession Of(SessionRecord record, string account)
    {
        var usage = CodeUsage.None;
        var models = new List<string>();
        foreach (var agent in record.Agents)
        {
            usage = usage.Plus(agent.Usage);
            UsageOverview.Join(models, agent.Models);
        }

        return new UsageSession(record.Session, account, record.Started, usage, models);
    }
}

/// <summary>The JSON of the overview the window reads, generated at build time.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UsageOverview))]
internal sealed partial class OverviewJson : JsonSerializerContext;
