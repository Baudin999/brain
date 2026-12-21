namespace Brain.Code;

/// <summary>
/// What the lines of one transcript add up to. Claude Code writes a message's usage on each line of the message, so the
/// last line of a message id stands once. Each prompt the agent was given starts a turn, which runs to the last line
/// before the next prompt, or to the last line of the file, so the time an agent waited between prompts is not counted.
/// </summary>
internal sealed class UsageLedger
{
    /// <summary>Claude Code gives the messages it wrote itself, not a model, a model name in angle brackets.</summary>
    private const char SyntheticModelMark = '<';

    private readonly Dictionary<string, CodeUsage> messages = new(StringComparer.Ordinal);
    private readonly List<string> models = [];
    private int compactions;
    private int turns;
    private long turnMs;
    private DateTimeOffset? turnBegan;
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

    /// <summary>The agent was given a prompt at <paramref name="at"/>: the turn before it ended with the last line written, and a new one begins. Said before the prompt's own line is stamped.</summary>
    public void Prompted(DateTimeOffset at)
    {
        turnMs += Running();
        turns++;
        turnBegan = at;
    }

    /// <summary>The message <paramref name="id"/> ran on <paramref name="model"/> and used <paramref name="usage"/>; a later line of the same message replaces it.</summary>
    public void Spoke(string id, string model, CodeUsage usage)
    {
        messages[id] = usage;
        if (model.Length == 0 || model[0] == SyntheticModelMark)
        {
            return;
        }

        if (!models.Contains(model))
        {
            models.Add(model);
        }
    }

    /// <summary>The conversation was compacted.</summary>
    public void Compacted() => compactions++;

    /// <summary>Forgets everything: the file was written anew.</summary>
    public void Clear()
    {
        messages.Clear();
        models.Clear();
        compactions = 0;
        turns = 0;
        turnMs = 0;
        turnBegan = null;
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

        return total.Plus(new CodeUsage(0, 0, 0, 0, turns, turnMs + Running(), compactions));
    }

    /// <summary>The milliseconds the turn that is open ran so far, from its prompt to the last line written; none while no turn is open.</summary>
    private long Running()
    {
        if (turnBegan is not { } began || last is not { } ended)
        {
            return 0;
        }

        return (long)(ended - began).TotalMilliseconds;
    }
}
