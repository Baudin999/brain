using System.Buffers.Text;
using System.Text;

namespace Brain.Gmail.Tests;

/// <summary>Gmail API answers for the tests, in the shape Gmail sends them.</summary>
internal static class Mail
{
    /// <summary>A body's data as Gmail sends it: <paramref name="text"/> in <paramref name="encoding"/>, UTF-8 by default, as base64url.</summary>
    public static string Body(string text, Encoding? encoding = null)
    {
        var bytes = (encoding ?? Encoding.UTF8).GetBytes(text);
        return Base64Url.EncodeToString(bytes);
    }

    public static string Headers(string from, string subject, string date, string to = "me@example.com") =>
        $$"""[{"name":"From","value":"{{from}}"},{"name":"To","value":"{{to}}"},{"name":"Subject","value":"{{subject}}"},{"name":"Date","value":"{{date}}"}]""";

    /// <summary>A thread of <c>format=metadata</c>: its messages with headers and no body.</summary>
    public static string Metadata(string id, params string[] headers)
    {
        var messages = headers.Select(header => $$$"""{"id":"m","threadId":"{{{id}}}","payload":{"headers":{{{header}}}}}""");
        return $$"""{"id":"{{id}}","messages":[{{string.Join(',', messages)}}]}""";
    }
}
