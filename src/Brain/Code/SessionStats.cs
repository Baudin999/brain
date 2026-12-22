namespace Brain.Code;

/// <summary>
/// A session's statistics from its transcripts: the session's own and each agent it sent, every one tallied as it grows
/// and kept between reads. The session is the open agent and every agent it sent; the record of every session,
/// <see cref="Usage.SessionRecords"/>, keeps these shares and sums the same <see cref="CodeUsage"/>.
/// </summary>
internal sealed class SessionStats
{
    /// <summary>The kind of the open agent's share.</summary>
    public const string Open = "open";

    private readonly Lock gate = new();
    private readonly Dictionary<string, UsageTally> tallies = new(StringComparer.Ordinal);

    /// <summary>The statistics of <paramref name="session"/>, the open agent <paramref name="openAgent"/> first, with <paramref name="quota"/> as claude last reported it.</summary>
    public CodeStats Of(Transcript session, string openAgent, CodeQuota? quota)
    {
        var agents = new List<CodeAgentUsage> { Share(session.Location, openAgent, Open, string.Empty, null).Agent };
        var sent = new List<(CodeAgentUsage Agent, DateTimeOffset? Started)>();
        foreach (var meta in session.Sent())
        {
            sent.Add(Share(meta.Transcript, meta.Type, CodeSent.KindOf(meta.Type), meta.Description, meta.ToolUseId));
        }

        agents.AddRange(sent.OrderBy(one => one.Started ?? DateTimeOffset.MaxValue).Select(one => one.Agent));
        var total = CodeUsage.None;
        foreach (var agent in agents)
        {
            total = total.Plus(agent.Usage);
        }

        return new CodeStats(total, agents, quota);
    }

    private (CodeAgentUsage Agent, DateTimeOffset? Started) Share(string file, string name, string kind, string detail, string? tool)
    {
        var tally = TallyOf(file).Read();
        return (new CodeAgentUsage(name, kind, detail, tool, tally.Models, tally.Usage), tally.Started);
    }

    private UsageTally TallyOf(string file)
    {
        lock (gate)
        {
            if (!tallies.TryGetValue(file, out var tally))
            {
                tally = new UsageTally(file);
                tallies[file] = tally;
            }

            return tally;
        }
    }
}
