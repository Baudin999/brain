using System.Text.Json;

namespace Brain.Gmail;

/// <summary>The headers of a message part as Gmail returns them, a list of name and value.</summary>
internal static class MailHeaders
{
    /// <summary>The value of the header <paramref name="name"/> of <paramref name="part"/>, matched without case, empty when it has none.</summary>
    public static string Of(JsonElement part, string name)
    {
        if (!part.TryGetProperty("headers", out var headers))
        {
            return string.Empty;
        }

        foreach (var header in headers.EnumerateArray())
        {
            if (string.Equals(header.GetProperty("name").GetString(), name, StringComparison.OrdinalIgnoreCase))
            {
                return header.GetProperty("value").GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }
}
