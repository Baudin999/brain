using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brain.PluginKit;

namespace Brain.Slack;

/// <summary>
/// The one class that calls Slack. Its four methods are the four calls the plugin makes, and each only reads, so nothing
/// here can send, edit, react to or delete a message. Every refusal Slack gives becomes a <see cref="SlackException"/>
/// that says what to do. The token goes into the Authorization header and nowhere else, and is read at each call, so a
/// login run while the server is up takes effect without a restart.
/// </summary>
internal sealed class SlackClient(HttpClient http, Workspace workspace, Func<UserToken> token)
{
    private const string Base = "https://slack.com/api/";
    private const string SearchContext = "assistant.search.context";
    private const string RateLimited = "ratelimited";
    private const int PageSize = 100;

    /// <summary>Checks the token, and answers with the team and the user it belongs to.</summary>
    public Task<JsonDocument> AuthTest(CancellationToken cancel) => Get("auth.test", cancel);

    public Task<JsonDocument> UserInfo(string user, CancellationToken cancel) =>
        Get($"users.info?user={Uri.EscapeDataString(user)}", cancel);

    /// <summary>One page of the thread <paramref name="thread"/>, the page <paramref name="cursor"/> names or the first when it is empty.</summary>
    public Task<JsonDocument> Replies(ThreadId thread, string cursor, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(thread);
        var query = $"conversations.replies?channel={thread.Channel}&ts={thread.Ts}&limit={PageSize}";
        if (cursor.Length > 0)
        {
            query += "&cursor=" + Uri.EscapeDataString(cursor);
        }

        return Get(query, cancel);
    }

    /// <summary>Searches messages with <paramref name="search"/>, the arguments of assistant.search.context. Slack takes a search as a POST; it changes nothing.</summary>
    public async Task<JsonDocument> Search(JsonObject search, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(search);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Base + SearchContext));
        request.Content = new StringContent(search.ToJsonString(), Encoding.UTF8, "application/json");
        return await Send(request, cancel).ConfigureAwait(false);
    }

    private async Task<JsonDocument> Get(string call, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Base + call));
        return await Send(request, cancel).ConfigureAwait(false);
    }

    private async Task<JsonDocument> Send(HttpRequestMessage request, CancellationToken cancel)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token().Value);
        var reaching = $"Slack for workspace {workspace.Name}";
        using var response = await Unreachable.Told(reaching, () => http.SendAsync(request, cancel), SlackException.Because, cancel).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw TooMany(response);
        }

        var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        var answer = Parsed(text) ?? throw new SlackException($"Slack answered {(int)response.StatusCode} for workspace {workspace.Name}, and not in JSON");
        if (answer.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
        {
            return answer;
        }

        using (answer)
        {
            var error = Json.Text(answer.RootElement, "error");
            if (error == RateLimited)
            {
                throw TooMany(response);
            }

            throw Refused(error, Json.Text(answer.RootElement, "needed"));
        }
    }

    /// <summary>The JSON object in <paramref name="text"/>, or null when it holds none, as an error page of a proxy does.</summary>
    private static JsonDocument? Parsed(string text)
    {
        try
        {
            var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Slack's rate limit, with the wait its Retry-After header names.</summary>
    private SlackException TooMany(HttpResponseMessage response)
    {
        var wait = "a minute";
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            wait = $"{delta.TotalSeconds} seconds";
        }

        return new SlackException($"Slack's rate limit for workspace {workspace.Name} is reached: wait {wait}, then try again") { SlackError = RateLimited };
    }

    /// <summary>Slack's refusal <paramref name="error"/> as what it means and what to do; <paramref name="needed"/> is the scope a missing_scope names.</summary>
    // navarone: 0000317
    private SlackException Refused(string error, string needed)
    {
        switch (error)
        {
            case "invalid_auth" or "not_authed" or "token_revoked" or "token_expired" or "account_inactive":
                return new SlackException($"Slack refused the token of workspace {workspace.Name} ({error}): run brain-slack login {workspace.Name} again") { SlackError = error, LoggedOut = true };
            case "feature_not_enabled" or "assistant_search_context_disabled":
                return new SlackException($"Slack has not enabled {SearchContext}, its search for apps, for workspace {workspace.Name} ({error}): search does not work there") { SlackError = error };
            case "channel_not_found" or "thread_not_found":
                return new SlackException($"workspace {workspace.Name} has no such thread, or its user cannot see it ({error})") { SlackError = error };
            case "missing_scope":
                return new SlackException($"the token of workspace {workspace.Name} lacks the scope {needed} (missing_scope): add it to the Slack app, install the app again and log in with the new token") { SlackError = error };
            default:
                return new SlackException($"Slack refused the read for workspace {workspace.Name}: {error}") { SlackError = error };
        }
    }
}
