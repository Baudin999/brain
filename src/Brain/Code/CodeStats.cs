using System.Text.Json.Serialization;

namespace Brain.Code;

/// <summary>
/// What a stretch of work cost, as the transcripts say it: the tokens read and written, the turns and how long they
/// ran, and how many times the conversation was compacted. It adds up with <see cref="Plus"/>, so an agent's share, a
/// session's total and later every session of an account are summed by the same code.
/// </summary>
/// <param name="Input">Input tokens the cache did not serve and did not store.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheWrite">Tokens written to the prompt cache, <c>cache_creation_input_tokens</c>.</param>
/// <param name="CacheRead">Tokens the prompt cache served, <c>cache_read_input_tokens</c>.</param>
/// <param name="Turns">Turns taken.</param>
/// <param name="TurnMs">Milliseconds the turns ran.</param>
/// <param name="Compactions">Times the conversation was compacted.</param>
internal sealed record CodeUsage(long Input, long Output, long CacheWrite, long CacheRead, int Turns, long TurnMs, int Compactions)
{
    /// <summary>No tokens, no turns, no compactions.</summary>
    public static CodeUsage None { get; } = new(0, 0, 0, 0, 0, 0, 0);

    /// <summary>The share of all input read that the cache served, or null before any input was read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? HitRate
    {
        get
        {
            var read = Input + CacheWrite + CacheRead;
            if (read == 0)
            {
                return null;
            }

            return (double)CacheRead / read;
        }
    }

    /// <summary>This usage and <paramref name="other"/> together.</summary>
    public CodeUsage Plus(CodeUsage other) => new(
        Input + other.Input,
        Output + other.Output,
        CacheWrite + other.CacheWrite,
        CacheRead + other.CacheRead,
        Turns + other.Turns,
        TurnMs + other.TurnMs,
        Compactions + other.Compactions);
}

/// <summary>One agent's share: its name and kind, what it was sent to do, the call that sent it, the models it ran on and its usage.</summary>
internal sealed record CodeAgentUsage(
    string Name,
    string Kind,
    string Detail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Tool,
    IReadOnlyList<string> Models,
    CodeUsage Usage);

/// <summary>One window of the user's Claude usage limit, as claude reported it: its name, the share used, 0 to 1, and when it resets, in unix seconds.</summary>
internal sealed record CodeQuotaWindow(string Name, double Used, long ResetsAt);

/// <summary>The usage limit as claude last reported it, and when, in unix seconds.</summary>
internal sealed record CodeQuota(IReadOnlyList<CodeQuotaWindow> Windows, long At);

/// <summary>
/// A session's statistics: its usage in all, each agent's share, the open agent first and each agent it sent after it in
/// the order it started, and the quota, null until claude reported it.
/// </summary>
internal sealed record CodeStats(
    CodeUsage Total,
    IReadOnlyList<CodeAgentUsage> Agents,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CodeQuota? Quota);
