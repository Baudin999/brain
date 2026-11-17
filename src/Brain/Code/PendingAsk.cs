using System.Text.RegularExpressions;

namespace Brain.Code;

/// <summary>
/// A <c>brain ask</c> Bash call in a transcript that has no result yet: the agent that made it still waits on it, or
/// went on without waiting. <see cref="Call"/> is the Agent call that sent the agent whose transcript holds it, null for
/// the session's own, <see cref="At"/> how many events that transcript holds, <see cref="Bash"/> the call's id and
/// <see cref="Command"/> its command.
/// </summary>
internal sealed record PendingAsk(string? Call, int At, string Bash, string Command)
{
    private static readonly Regex AskCommand = new(@"(^|[\s;&|(])brain\s+ask(\s|$)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The asks waiting in <paramref name="events"/>, an agent's transcript, leaving out the calls in <paramref name="claimed"/>.</summary>
    public static List<PendingAsk> In(IReadOnlyList<CodeEvent> events, string? call, IReadOnlySet<string> claimed)
    {
        var answered = events.Where(one => one.Kind == CodeEvent.Result && one.Id is not null).Select(one => one.Id!).ToHashSet(StringComparer.Ordinal);
        var waiting = new List<PendingAsk>();
        foreach (var one in events)
        {
            if (one.Name != "Bash" || one.Id is null)
            {
                continue;
            }

            var command = one.Input?.GetValueOrDefault("command") ?? string.Empty;
            if (!AskCommand.IsMatch(command) || answered.Contains(one.Id) || claimed.Contains(one.Id))
            {
                continue;
            }

            waiting.Add(new PendingAsk(call, events.Count, one.Id, command));
        }

        return waiting;
    }
}
