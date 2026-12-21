namespace Brain.Code;

/// <summary>
/// What the lines of one transcript add up to. Claude Code writes a message's usage on each line of the message, so the
/// last line of a message id stands once. A turn is a <c>turn_duration</c> entry; with none, as in an agent's transcript,
/// the messages are one turn from the first line to the last.
/// </summary>
internal sealed class UsageLedger
{
    private readonly Dictionary<string, CodeUsage> messages = new(StringComparer.Ordinal);
    private readonly List<string> models = [];
    private int compactions;
    private int turns;
    private long turnMs;
    private DateTimeOffset? last;

    /// <summary>When the first line was written, or null before any was.</summary>
    public DateTimeOffset? Started { get; private set; }

    /// <summary>The models the messages ran on, in the order they first spoke.</summary>
    public IReadOnlyList<string> Models => models;

    /// <summary>A line was written at <paramref name="at"/>.</summary>
    public void Stamped(DateTimeOffset at)
    {
        Started ??= at;
        last = at;
    }

    /// <summary>The message <paramref name="id"/> ran on <paramref name="model"/> and used <paramref name="usage"/>; a later line of the same message replaces it.</summary>
    public void Spoke(string id, string model, CodeUsage usage)
    {
        messages[id] = usage;
        if (model.Length > 0 && !model.StartsWith('<') && !models.Contains(model))
        {
            models.Add(model);
        }
    }

    /// <summary>The conversation was compacted.</summary>
    public void Compacted() => compactions++;

    /// <summary>A turn ran for <paramref name="ms"/> milliseconds.</summary>
    public void Turned(long ms)
    {
        turns++;
        turnMs += ms;
    }

    /// <summary>Forgets everything: the file was written anew.</summary>
    public void Clear()
    {
        messages.Clear();
        models.Clear();
        compactions = 0;
        turns = 0;
        turnMs = 0;
        Started = null;
        last = null;
    }

    /// <summary>The usage of every message, with the turns and compactions.</summary>
    public CodeUsage Usage()
    {
        var total = CodeUsage.None;
        foreach (var message in messages.Values)
        {
            total = total.Plus(message);
        }

        var counted = turns;
        var ran = turnMs;
        if (counted == 0 && messages.Count > 0 && Started is { } begun && last is { } ended)
        {
            counted = 1;
            ran = (long)(ended - begun).TotalMilliseconds;
        }

        return total.Plus(new CodeUsage(0, 0, 0, 0, counted, ran, compactions));
    }
}
