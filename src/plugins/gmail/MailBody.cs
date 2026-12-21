using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Brain.Gmail;

/// <summary>
/// The text of a message, from the MIME tree Gmail returns: its first text/plain part, or the text of its first
/// text/html part when it has no plain one. Attachments, the parts with a file name, are never read.
/// </summary>
internal static partial class MailBody
{
    private const string Plain = "text/plain";
    private const string Html = "text/html";

    // navarone: 0000237
    public static string Of(JsonElement payload)
    {
        var plain = FirstPart(payload, Plain);
        if (plain is { } plainPart)
        {
            return Decode(plainPart).Trim();
        }

        var html = FirstPart(payload, Html);
        if (html is { } htmlPart)
        {
            return TextOfHtml(Decode(htmlPart));
        }

        return string.Empty;
    }

    private static JsonElement? FirstPart(JsonElement part, string mimeType)
    {
        if (IsAttachment(part))
        {
            return null;
        }

        if (part.GetProperty("mimeType").GetString() == mimeType && part.TryGetProperty("body", out var body) && body.TryGetProperty("data", out _))
        {
            return part;
        }

        if (!part.TryGetProperty("parts", out var parts))
        {
            return null;
        }

        foreach (var child in parts.EnumerateArray())
        {
            var found = FirstPart(child, mimeType);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static bool IsAttachment(JsonElement part)
    {
        if (!part.TryGetProperty("filename", out var filename))
        {
            return false;
        }

        return !string.IsNullOrEmpty(filename.GetString());
    }

    /// <summary>The part's body, base64url as Gmail sends it, read in the charset its Content-Type names.</summary>
    private static string Decode(JsonElement part)
    {
        var data = part.GetProperty("body").GetProperty("data").GetString() ?? string.Empty;
        var bytes = Base64Url.DecodeFromChars(data);
        return Charset(part).GetString(bytes);
    }

    private static Encoding Charset(JsonElement part)
    {
        var match = CharsetParameter().Match(MailHeaders.Of(part, "Content-Type"));
        if (!match.Success)
        {
            return Encoding.UTF8;
        }

        return EncodingNamed(match.Groups[1].Value);
    }

    /// <summary>
    /// The encoding named <paramref name="name"/>: one of the code pages mail is written in, such as windows-1252, one .NET
    /// knows without them, such as utf-8, or UTF-8 when the name is neither.
    /// </summary>
    private static Encoding EncodingNamed(string name)
    {
        var codePage = CodePagesEncodingProvider.Instance.GetEncoding(name);
        if (codePage is not null)
        {
            return codePage;
        }

        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    /// <summary>The text an HTML body shows: scripts and styles dropped, block ends as line breaks, tags removed, entities decoded.</summary>
    private static string TextOfHtml(string html)
    {
        var text = Hidden().Replace(html, string.Empty);
        text = BlockEnd().Replace(text, "\n");
        text = Tag().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = BlankLines().Replace(text, "\n\n");
        return text.Trim();
    }

    [GeneratedRegex("""charset\s*=\s*"?([^";\s]+)"?""", RegexOptions.IgnoreCase)]
    private static partial Regex CharsetParameter();

    [GeneratedRegex(@"<(script|style|head)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|tr|li|h[1-6]|table|blockquote)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s*\n\s*\n\s*")]
    private static partial Regex BlankLines();
}
