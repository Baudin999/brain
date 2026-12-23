using System.Text.Json;

namespace Brain.Models;

/// <summary>The JSON object in a model's answer: the text between its first <c>{</c> and its last <c>}</c>.</summary>
internal static class AnswerJson
{
    private const char Open = '{';
    private const char Close = '}';

    /// <summary>
    /// What <paramref name="read"/> makes of the JSON object in <paramref name="answer"/>; null when the answer holds no
    /// object, the object does not parse, or <paramref name="read"/> refuses it.
    /// </summary>
    public static T? Read<T>(string answer, Func<JsonElement, T?> read)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(read);
        var start = answer.IndexOf(Open, StringComparison.Ordinal);
        var end = answer.LastIndexOf(Close);
        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(answer[start..(end + 1)]);
            return read(json.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
