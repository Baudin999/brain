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
    bool? IsMeta,
    bool? IsCompactSummary,
    UsageOrigin? Origin,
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

    /// <summary>Adds what the line says to <paramref name="ledger"/>: a prompt, when it was written, a message's usage or a compaction.</summary>
    public void Into(UsageLedger ledger)
    {
        var at = At;
        if (at is { } began && PromptLines.Is(this))
        {
            ledger.Prompted(began);
        }

        if (at is { } written)
        {
            ledger.Stamped(written);
        }

        if (Type == "assistant")
        {
            Message?.Into(ledger, Uuid);
        }

        if (Subtype == "compact_boundary")
        {
            ledger.Compacted();
        }
    }
}

/// <summary>Where a line came from, as Claude Code names it: <c>peer</c> for a message another agent sent.</summary>
internal sealed record UsageOrigin(string? Kind);

/// <summary>The message of a line: its id, its model, its usage and its content.</summary>
internal sealed record UsageMessage(string? Id, string? Model, UsageTokens? Usage, JsonElement Content)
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
