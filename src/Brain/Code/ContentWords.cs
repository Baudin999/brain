using System.Text.Json;

namespace Brain.Code;

/// <summary>What the content of a transcript message holds: words, or a tool's result.</summary>
internal static class ContentWords
{
    /// <summary>The content is words: a string, or blocks one of which is text and none a tool's result.</summary>
    public static bool Held(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String)
        {
            return true;
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var kinds = content.EnumerateArray().Select(BlockKind).ToList();
        return kinds.Contains("text") && !kinds.Contains("tool_result");
    }

    private static string BlockKind(JsonElement block)
    {
        if (block.ValueKind == JsonValueKind.Object && block.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String)
        {
            return kind.GetString()!;
        }

        return string.Empty;
    }
}
