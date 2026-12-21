using System.Text;

namespace Brain.Gmail.Tests;

/// <summary>Gmail API answers for the tests, in the shape Gmail sends them.</summary>
internal static class Mail
{
    public static string Base64Url(string text, Encoding? encoding = null)
    {
        var bytes = (encoding ?? Encoding.UTF8).GetBytes(text);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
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
