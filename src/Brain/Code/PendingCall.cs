using System.Text.RegularExpressions;

namespace Brain.Code;

/// <summary>
/// A pending call of a session command: a <c>brain ask</c> or <c>brain execute</c> Bash call in a transcript that has
/// no result yet, since the agent that made it still waits on it or went on without waiting. <see cref="Call"/> is the
/// Agent call that sent the agent whose transcript holds it, null for the session's own, <see cref="At"/> how many
/// events that transcript holds, <see cref="Bash"/> the call's id and <see cref="Command"/> its command line.
/// </summary>
internal sealed record PendingCall(string? Call, int At, string Bash, string Command)
{
    /// <summary>A command line that runs <c>brain ask</c>.</summary>
    public static readonly Regex Ask = Of("ask");

    /// <summary>A command line that runs <c>brain execute</c>.</summary>
    public static readonly Regex Execute = Of("execute");

    /// <summary>
    /// Whether the command line holds <paramref name="lead"/>, as the JSON it hands in writes it: a quote or a
    /// backslash in the text shows escaped. A command that writes its JSON some other way, as \u escapes, holds nothing
    /// and stays unplaced.
    /// </summary>
    public bool Holds(string lead)
    {
        if (lead.Length == 0)
        {
            return false;
        }

        var escaped = lead.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return Command.Contains(lead, StringComparison.Ordinal) || Command.Contains(escaped, StringComparison.Ordinal);
    }

    /// <summary>
    /// The calls of <paramref name="command"/> waiting in <paramref name="events"/>, an agent's transcript, leaving out
    /// the calls in <paramref name="claimed"/>.
    /// </summary>
    public static List<PendingCall> In(IReadOnlyList<CodeEvent> events, string? call, Regex command, IReadOnlySet<string> claimed)
    {
        var answered = events.Where(one => one.Kind == CodeEvent.Result && one.Id is not null).Select(one => one.Id!).ToHashSet(StringComparer.Ordinal);
        var waiting = new List<PendingCall>();
        foreach (var one in events)
        {
            if (one.Name != "Bash" || one.Id is null)
            {
                continue;
            }

            var line = one.Input?.GetValueOrDefault("command") ?? string.Empty;
            if (!command.IsMatch(line) || answered.Contains(one.Id) || claimed.Contains(one.Id))
            {
                continue;
            }

            waiting.Add(new PendingCall(call, events.Count, one.Id, line));
        }

        return waiting;
    }

    private static Regex Of(string verb) =>
        new(@"(^|[\s;&|(])brain\s+" + verb + @"(\s|$)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
}
