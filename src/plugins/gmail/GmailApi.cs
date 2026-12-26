using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Brain.PluginKit;

namespace Brain.Gmail;

/// <summary>A thread as a search lists it, from its latest message.</summary>
internal sealed record ThreadSummary(string Id, string Subject, string From, string Date, string Snippet);

/// <summary>One message of a thread, by Gmail's message id, its body as plain text.</summary>
internal sealed record MailMessage(string Id, string From, string To, string Date, string Subject, string Body);

internal sealed record MailThread(string Id, IReadOnlyList<MailMessage> Messages);

/// <summary>
/// The reads of the Gmail API this server makes: list the threads a query matches, get one thread whole, and get the
/// newest threads whole. Every call is a GET with a read-only token, so nothing here can change the mailbox.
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

    /// <summary>The address of the account the token belongs to, from Gmail's profile.</summary>
    public async Task<string> Address(CancellationToken cancel)
    {
        using var profile = await Get("profile", cancel).ConfigureAwait(false);
        return profile.RootElement.GetProperty("emailAddress").GetString() ?? string.Empty;
    }

    /// <summary>Lists one thread, the smallest read a search makes, to prove the account can be read.</summary>
    public async Task Probe(CancellationToken cancel)
    {
        using var listed = await Get("threads?maxResults=1", cancel).ConfigureAwait(false);
    }

    /// <summary>The newest <paramref name="limit"/> threads of the mailbox, newest first, each whole.</summary>
    public async Task<IReadOnlyList<MailThread>> Newest(int limit, CancellationToken cancel)
    {
        var ids = new List<string>();
        using (var listed = await Get($"threads?maxResults={limit}", cancel).ConfigureAwait(false))
        {
            if (listed.RootElement.TryGetProperty("threads", out var threads))
            {
                foreach (var thread in threads.EnumerateArray())
                {
                    ids.Add(Id(thread, "a listed thread"));
                }
            }
        }

        var whole = new List<MailThread>();
        foreach (var id in ids)
        {
            whole.Add(await Fetch(id, cancel).ConfigureAwait(false));
        }

        return whole;
    }

    public async Task<MailThread> Fetch(string threadId, CancellationToken cancel)
    {
        using var thread = await Get($"threads/{Uri.EscapeDataString(threadId)}?format=full", cancel).ConfigureAwait(false);
        var messages = new List<MailMessage>();
        foreach (var message in thread.RootElement.GetProperty("messages").EnumerateArray())
        {
            var payload = message.GetProperty("payload");
            messages.Add(new MailMessage(
                Id(message, $"a message of thread {threadId}"),
                MailHeaders.Of(payload, "From"),
                MailHeaders.Of(payload, "To"),
                MailHeaders.Of(payload, "Date"),
                MailHeaders.Of(payload, "Subject"),
                MailBody.Of(payload)));
        }

        return new MailThread(threadId, messages);
    }

    /// <summary>The id of <paramref name="element"/>, refused when Gmail sent none: a missing id is never made up.</summary>
    private static string Id(JsonElement element, string what)
    {
        if (!element.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String)
        {
            throw new GmailException($"Gmail sent {what} with no id");
        }

        return id.GetString()!;
    }

    /// <summary>GETs <paramref name="path"/>; a token Gmail refuses is refreshed once, and any other refusal is told.</summary>
    // navarone: 0000256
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
        return await Unreachable.Told(reaching, () => http.SendAsync(request, cancel), GmailException.Because, cancel).ConfigureAwait(false);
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

        throw Refused(text, (int)response.StatusCode, tokens.Account);
    }

    /// <summary>
    /// Gmail's refusal as a failure that carries the reason Gmail named, the one of its ErrorInfo or else of its first
    /// error, and the page it names to fix it: the activation page of a disabled API, or the first help link.
    /// </summary>
    private static GmailException Refused(string text, int status, Account account)
    {
        string message = text;
        string? reason = null;
        Uri? fix = null;
        try
        {
            using var parsed = JsonDocument.Parse(text);
            var error = parsed.RootElement.GetProperty("error");
            message = error.GetProperty("message").GetString() ?? text;
            reason = Reason(error);
            fix = FixPage(error);
        }
        catch (Exception unreadable) when (unreadable is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Gmail answered with no error of its own shape; its text is the message.
        }

        return new GmailException($"Gmail answered {status} for account {account.Name}: {message}") { GmailReason = reason, FixPage = fix };
    }

    private static string? Reason(JsonElement error)
    {
        foreach (var detail in Array(error, "details"))
        {
            if (detail.TryGetProperty("reason", out var reason))
            {
                return reason.GetString();
            }
        }

        foreach (var each in Array(error, "errors"))
        {
            if (each.TryGetProperty("reason", out var reason))
            {
                return reason.GetString();
            }
        }

        return null;
    }

    private static Uri? FixPage(JsonElement error)
    {
        foreach (var detail in Array(error, "details"))
        {
            if (detail.TryGetProperty("metadata", out var metadata) && metadata.TryGetProperty("activationUrl", out var activation))
            {
                return Page(activation.GetString());
            }

            foreach (var link in Array(detail, "links"))
            {
                if (link.TryGetProperty("url", out var url))
                {
                    return Page(url.GetString());
                }
            }
        }

        return null;
    }

    private static JsonElement[] Array(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. array.EnumerateArray()];
    }

    /// <summary>The page at <paramref name="url"/> when it is one of Google's over https, or null: an error names nothing else to open.</summary>
    private static Uri? Page(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var host = page.Host;
        if (host == "google.com" || host.EndsWith(".google.com", StringComparison.Ordinal))
        {
            return page;
        }

        return null;
    }
}
