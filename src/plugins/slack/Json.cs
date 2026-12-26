using System.Text.Json;

namespace Brain.Slack;

/// <summary>Reads Slack's JSON, where a field that does not apply is missing, null or empty alike.</summary>
internal static class Json
{
    /// <summary>The string <paramref name="name"/> of <paramref name="element"/>, empty when it has none.</summary>
    public static string Text(JsonElement element, string name)
    {
        var value = Field(element, name);
        if (value.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return value.GetString()!;
    }

    /// <summary>The first of the strings <paramref name="names"/> of <paramref name="element"/> that is not empty, or empty when all are.</summary>
    public static string FirstText(JsonElement element, params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            var text = Text(element, name);
            if (text.Length > 0)
            {
                return text;
            }
        }

        return string.Empty;
    }

    /// <summary>The field <paramref name="name"/> of <paramref name="element"/>, or an undefined element, which has no field itself, when it has none.</summary>
    public static JsonElement Field(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return default;
        }

        return value;
    }

    /// <summary>The items of the array <paramref name="name"/> of <paramref name="element"/>, none when it has no such array.</summary>
    public static IEnumerable<JsonElement> Items(JsonElement element, string name)
    {
        var array = Field(element, name);
        if (array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return array.EnumerateArray();
    }
}
