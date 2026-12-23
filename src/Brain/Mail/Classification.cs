using System.Text.Json;

namespace Brain.Mail;

/// <summary>
/// How a thread is sorted, in two independent fields, because acting is different from importance: Alert says the
/// thread needs the reader to act now, and Category is how worth reading it is, one of <see cref="Categories"/>. The
/// summary is one or two plain sentences.
/// </summary>
internal sealed record Classification(bool Alert, string Category, string Summary)
{
    public const string Important = "important";
    public const string Info = "info";
    public const string Junk = "junk";

    /// <summary>Stored, never shown.</summary>
    public const string Blocked = "blocked";

    public const int MaxSummary = 400;

    private const char Open = '{';
    private const char Close = '}';
    private const string AlertProperty = "alert";
    private const string CategoryProperty = "category";
    private const string SummaryProperty = "summary";
    private const int Properties = 3;

    public static readonly IReadOnlyList<string> Categories = [Important, Info, Junk, Blocked];

    /// <summary>
    /// The classification in a model's answer: the JSON object between its first <c>{</c> and its last <c>}</c>, with
    /// exactly a boolean alert, a category of <see cref="Categories"/> and a summary of at most
    /// <see cref="MaxSummary"/> characters once it is one line, and nothing more. Null when the answer is not one: the
    /// mail the model read is untrusted, so anything else is refused, never guessed at.
    /// </summary>
    public static Classification? Parse(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var start = answer.IndexOf(Open, StringComparison.Ordinal);
        var end = answer.LastIndexOf(Close);
        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(answer[start..(end + 1)]);
            return Read(json.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // navarone: 0000291
    private static Classification? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Three fields, each found by its name below, leave no room for a fourth or for one named twice.
        if (root.EnumerateObject().Count() != Properties)
        {
            return null;
        }

        if (!root.TryGetProperty(AlertProperty, out var alert) || alert.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return null;
        }

        if (!root.TryGetProperty(CategoryProperty, out var category) || category.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        if (!Categories.Contains(category.GetString(), StringComparer.Ordinal))
        {
            return null;
        }

        if (!root.TryGetProperty(SummaryProperty, out var summary) || summary.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var line = MailText.Line(summary.GetString()!);
        if (line.Length == 0 || line.Length > MaxSummary)
        {
            return null;
        }

        return new Classification(alert.GetBoolean(), category.GetString()!, line);
    }
}
