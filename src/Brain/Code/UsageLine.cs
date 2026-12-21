using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brain.Code;

/// <summary>The fields of a transcript line the statistics read; Claude Code's own names.</summary>
internal sealed record UsageLine(
    string? Type,
    string? Subtype,
    string? Timestamp,
    string? Uuid,
    [property: JsonPropertyName("durationMs")] long? DurationMs,
    UsageMessage? Message)
{
    /// <summary>The line <paramref name="text"/> says, or null for one that is no JSON or holds no such fields.</summary>
    public static UsageLine? Of(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, CodeJson.Default.UsageLine);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>When the line was written, or null when it names no time.</summary>
    [JsonIgnore]
    public DateTimeOffset? At
    {
        get
        {
            if (DateTimeOffset.TryParse(Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
            {
                return at;
            }

            return null;
        }
    }

    /// <summary>Adds what the line says to <paramref name="ledger"/>: when it was written, a message's usage, a compaction or a turn's time.</summary>
    public void Into(UsageLedger ledger)
    {
        if (At is { } at)
        {
            ledger.Stamped(at);
        }

        if (Type == "assistant")
        {
            Message?.Into(ledger, Uuid);
        }

        if (Subtype == "compact_boundary")
        {
            ledger.Compacted();
        }

        if (Subtype == "turn_duration" && DurationMs is { } ms)
        {
            ledger.Turned(ms);
        }
    }
}

/// <summary>The message of an assistant line: its id, its model and its usage.</summary>
internal sealed record UsageMessage(string? Id, string? Model, UsageTokens? Usage)
{
    /// <summary>Adds the message's usage to <paramref name="ledger"/> under its id, or <paramref name="line"/>, the id of the line, when it names none.</summary>
    public void Into(UsageLedger ledger, string? line)
    {
        if (Usage is null)
        {
            return;
        }

        ledger.Spoke(Id ?? line ?? string.Empty, Model ?? string.Empty, Usage.Counted());
    }
}

/// <summary>The token counts of a message's usage.</summary>
internal sealed record UsageTokens(
    [property: JsonPropertyName("input_tokens")] long InputTokens,
    [property: JsonPropertyName("output_tokens")] long OutputTokens,
    [property: JsonPropertyName("cache_creation_input_tokens")] long CacheCreationInputTokens,
    [property: JsonPropertyName("cache_read_input_tokens")] long CacheReadInputTokens)
{
    /// <summary>The tokens as a usage of no turns and no compactions.</summary>
    public CodeUsage Counted() => new(InputTokens, OutputTokens, CacheCreationInputTokens, CacheReadInputTokens, 0, 0, 0);
}
