using System.Text.Json;
using System.Text.RegularExpressions;

namespace Brain.Slack;

/// <summary>
/// The text of a message as a reader sees it, from Slack's markup: a mention by the person's name, a channel by its name,
/// a link as its label and URL, and the three characters Slack escapes, as written.
/// </summary>
internal sealed partial class MessageText(People people)
{
    /// <summary>
    /// The whole text of <paramref name="message"/>: what was typed, then the text of each attachment, where many apps put
    /// all they say, then the name of each file.
    /// </summary>
    public async Task<string> Of(JsonElement message, CancellationToken cancel)
    {
        var parts = new List<string> { Json.Text(message, "text") };
        foreach (var attachment in Json.Items(message, "attachments"))
        {
            parts.Add(Attached(attachment));
        }

        foreach (var file in Json.Items(message, "files"))
        {
            parts.Add($"[file: {Json.FirstText(file, "title", "name", "id")}]");
        }

        var written = parts.Where(part => part.Length > 0);
        return await Plain(string.Join('\n', written), cancel).ConfigureAwait(false);
    }

    /// <summary><paramref name="markup"/>, text as Slack writes it, as a reader sees it.</summary>
    // navarone: 0000316
    public async Task<string> Plain(string markup, CancellationToken cancel)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match mention in Mention().Matches(markup))
        {
            var id = mention.Groups[1].Value;
            names[id] = await people.Name(id, cancel).ConfigureAwait(false);
        }

        var shown = Reference().Replace(markup, reference => Shown(reference.Groups[1].Value, reference.Groups[2].Value, names));
        return shown
            .Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&gt;", ">", StringComparison.Ordinal)
            .Replace("&amp;", "&", StringComparison.Ordinal);
    }

    private static string Attached(JsonElement attachment)
    {
        string[] parts = [Json.Text(attachment, "pretext"), Json.Text(attachment, "title"), Json.Text(attachment, "text")];
        var text = string.Join('\n', parts.Where(part => part.Length > 0));
        if (text.Length > 0)
        {
            return text;
        }

        return Json.Text(attachment, "fallback");
    }

    /// <summary>What a reader sees of the reference <paramref name="target"/> with its <paramref name="label"/>, which is empty when it has none.</summary>
    private static string Shown(string target, string label, Dictionary<string, string> names)
    {
        var id = target[1..];
        switch (target[0])
        {
            case '@' when names.TryGetValue(id, out var name):
                return "@" + name;
            case '#' when label.Length > 0:
                return "#" + label;
            case '@' or '#':
                return target;
            case '!' when label.Length > 0:
                return label;
            case '!':
                return "@" + id;
            default:
                return Link(target, label);
        }
    }

    private static string Link(string url, string label)
    {
        if (label.Length == 0 || label == url)
        {
            return url;
        }

        return $"{label} ({url})";
    }

    [GeneratedRegex(@"<@([A-Z0-9]+)(?:\|[^<>]*)?>")]
    private static partial Regex Mention();

    [GeneratedRegex(@"<([^<>|]+)(?:\|([^<>]*))?>")]
    private static partial Regex Reference();
}
