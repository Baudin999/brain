using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Brain.Gmail;

/// <summary>A thread as a search lists it, from its latest message.</summary>
internal sealed record ThreadSummary(string Id, string Subject, string From, string Date, string Snippet);

/// <summary>One message of a thread, its body as plain text.</summary>
internal sealed record MailMessage(string From, string To, string Date, string Subject, string Body);

internal sealed record MailThread(string Id, IReadOnlyList<MailMessage> Messages);

/// <summary>
/// The two reads of the Gmail API this server makes: list the threads a query matches, and get one thread whole. Every
/// call is a GET with a read-only token, so nothing here can change the mailbox.
/// </summary>
internal sealed class GmailApi(HttpClient http, AccessTokens tokens)
{
    private const string Base = "https://gmail.googleapis.com/gmail/v1/users/me/";
    private const string SummaryHeaders = "&metadataHeaders=From&metadataHeaders=Subject&metadataHeaders=Date";

    public async Task<IReadOnlyList<ThreadSummary>> Search(string query, int limit, CancellationToken cancel)
    {
        using var listed = await Get($"threads?q={Uri.EscapeDataString(query)}&maxResults={limit}", cancel).ConfigureAwait(false);
        if (!listed.RootElement.TryGetProperty("threads", out var threads))
        {
            return [];
        }

        var summaries = new List<ThreadSummary>();
        foreach (var thread in threads.EnumerateArray())
        {
            var id = thread.GetProperty("id").GetString() ?? string.Empty;
            var snippet = WebUtility.HtmlDecode(thread.GetProperty("snippet").GetString() ?? string.Empty);
            using var detail = await Get($"threads/{Uri.EscapeDataString(id)}?format=metadata{SummaryHeaders}", cancel).ConfigureAwait(false);
            var latest = detail.RootElement.GetProperty("messages").EnumerateArray().Last();
            var payload = latest.GetProperty("payload");
            summaries.Add(new ThreadSummary(id, MailHeaders.Of(payload, "Subject"), MailHeaders.Of(payload, "From"), MailHeaders.Of(payload, "Date"), snippet));
        }

        return summaries;
    }

    public async Task<MailThread> Fetch(string threadId, CancellationToken cancel)
    {
        using var thread = await Get($"threads/{Uri.EscapeDataString(threadId)}?format=full", cancel).ConfigureAwait(false);
        var messages = new List<MailMessage>();
        foreach (var message in thread.RootElement.GetProperty("messages").EnumerateArray())
        {
            var payload = message.GetProperty("payload");
            messages.Add(new MailMessage(
                MailHeaders.Of(payload, "From"),
                MailHeaders.Of(payload, "To"),
                MailHeaders.Of(payload, "Date"),
                MailHeaders.Of(payload, "Subject"),
                MailBody.Of(payload)));
        }

        return new MailThread(threadId, messages);
    }

    /// <summary>GETs <paramref name="path"/>; a token Gmail refuses is refreshed once, and any other refusal is told.</summary>
    private async Task<JsonDocument> Get(string path, CancellationToken cancel)
    {
        using var first = await Send(path, cancel).ConfigureAwait(false);
        if (first.StatusCode != HttpStatusCode.Unauthorized)
        {
            return await Read(first, path, cancel).ConfigureAwait(false);
        }

        tokens.Forget();
        using var second = await Send(path, cancel).ConfigureAwait(false);
        return await Read(second, path, cancel).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> Send(string path, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Base + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.Current(cancel).ConfigureAwait(false));
        var reaching = $"Gmail for account {tokens.Account.Name}";
        return await Unreachable.Told(reaching, () => http.SendAsync(request, cancel), cancel).ConfigureAwait(false);
    }

    private async Task<JsonDocument> Read(HttpResponseMessage response, string path, CancellationToken cancel)
    {
        var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return JsonDocument.Parse(text);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new GmailException($"account {tokens.Account.Name} has no such thread or message: {path}");
        }

        throw new GmailException($"Gmail answered {(int)response.StatusCode} for account {tokens.Account.Name}: {GmailError(text)}");
    }

    private static string GmailError(string text)
    {
        try
        {
            using var error = JsonDocument.Parse(text);
            return error.RootElement.GetProperty("error").GetProperty("message").GetString() ?? text;
        }
        catch (Exception unreadable) when (unreadable is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return text;
        }
    }
}
