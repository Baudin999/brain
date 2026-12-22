using System.Text.RegularExpressions;

namespace Brain.Code;

/// <summary>
/// Who made a call of a session command, a <c>brain ask</c> or a <c>brain execute</c>: the session's own agent, or an
/// agent it sent. Neither carries the name of its agent, so the server finds it in the transcripts: the agent whose
/// transcript holds such a Bash call that has no result yet. <see cref="Call"/> is the Agent call that sent that agent,
/// or null for the session's own agent, and <see cref="At"/> is how many events that agent's transcript holds, so the
/// window draws the questions or the commands after them. <see cref="Bash"/> is the Bash call, null when none was
/// found.
/// </summary>
internal sealed record CalledBy(string? Call, int At, string? Bash)
{
    /// <summary>
    /// Finds who made a call of <paramref name="command"/> among the calls waiting in <paramref name="session"/>'s
    /// transcript and in those of the agents it sent that still run, leaving out the calls in
    /// <paramref name="claimed"/>, which earlier ones took. A waiting call is the one only when its command line holds
    /// <paramref name="lead"/>, the first line of what it hands in, whatever the number of waiting calls: a call not
    /// yet written to its transcript must not hand its document to another agent. When exactly one call holds it, that
    /// is the one; otherwise it stays with the session's own agent, not placed.
    /// </summary>
    public static CalledBy Find(Transcript session, SentAgents sent, Regex command, string lead, IReadOnlySet<string> claimed)
    {
        var own = session.All();
        var found = PendingCall.In(own, null, command, claimed);
        foreach (var meta in session.Sent())
        {
            if (meta.Ended || sent.Opened(meta) is not { } agent)
            {
                continue;
            }

            found.AddRange(PendingCall.In(agent.All(), meta.ToolUseId, command, claimed));
        }

        var matching = found.Where(one => one.Holds(lead)).ToList();
        if (matching.Count == 1)
        {
            return new CalledBy(matching[0].Call, matching[0].At, matching[0].Bash);
        }

        return new CalledBy(null, own.Count, null);
    }
}
