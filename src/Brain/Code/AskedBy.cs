namespace Brain.Code;

/// <summary>
/// Where a <c>brain ask</c> came from: the session's own agent, or an agent it sent. The ask carries no name of its
/// agent, so the server finds it in the transcripts: the agent whose transcript holds a <c>brain ask</c> Bash call that
/// has no result yet. <see cref="Call"/> is the Agent call that sent the asking agent, or null for the session's own
/// agent, and <see cref="At"/> is how many events that agent's transcript holds, so the window draws the ask after them.
/// <see cref="Bash"/> is the Bash call that asks, null when none was found.
/// </summary>
internal sealed record AskedBy(string? Call, int At, string? Bash)
{
    /// <summary>
    /// Finds who asks <paramref name="document"/> among the calls waiting in <paramref name="session"/>'s transcript and
    /// in those of the agents it sent that still run, leaving out the calls in <paramref name="claimed"/>, which earlier
    /// asks took. A waiting call is the ask only when its command holds the first question's first line, whatever the
    /// number of waiting calls: a call not yet written to its transcript must not hand its ask to another agent. When
    /// exactly one call holds it, that is the ask; otherwise the ask stays with the session's own agent, not placed.
    /// </summary>
    public static AskedBy Find(Transcript session, SentAgents sent, AskDocument document, IReadOnlySet<string> claimed)
    {
        var own = session.All();
        var found = PendingAsk.In(own, null, claimed);
        foreach (var meta in session.Sent())
        {
            if (meta.Ended || sent.Opened(meta) is not { } agent)
            {
                continue;
            }

            found.AddRange(PendingAsk.In(agent.All(), meta.ToolUseId, claimed));
        }

        var lead = document.FirstLine();
        var matching = found.Where(one => one.Holds(lead)).ToList();
        if (matching.Count == 1)
        {
            return new AskedBy(matching[0].Call, matching[0].At, matching[0].Bash);
        }

        return new AskedBy(null, own.Count, null);
    }
}
