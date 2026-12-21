namespace Brain.Code;

/// <summary>
/// The usage one Claude Code transcript holds, read as it grows: each read takes only what was added since the last.
/// </summary>
internal sealed class UsageTally(string path)
{
    private readonly Lock gate = new();
    private readonly LineTail tail = new(path);
    private readonly UsageLedger ledger = new();

    /// <summary>The usage the transcript holds now, with the models it ran on and when its first line was written.</summary>
    public Tallied Read()
    {
        lock (gate)
        {
            var (lines, restarted) = tail.Next();
            if (restarted)
            {
                ledger.Clear();
            }

            foreach (var line in lines)
            {
                UsageLine.Of(line)?.Into(ledger);
            }

            return new Tallied(ledger.Usage(), [.. ledger.Models], ledger.Started);
        }
    }
}

/// <summary>What a transcript's tally says: its usage, its models and when its first line was written.</summary>
internal sealed record Tallied(CodeUsage Usage, IReadOnlyList<string> Models, DateTimeOffset? Started);
