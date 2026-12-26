using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brain.PluginKit;

namespace Brain.Slack;

/// <summary>A message as a search lists it, with the id of the thread it is in.</summary>
internal sealed record FoundMessage(string Thread, string Date, string Channel, string From, string Text);

/// <summary>One message of a thread, as plain text.</summary>
internal sealed record SlackMessage(string Date, string From, string Text);

internal sealed record SlackThread(string Id, IReadOnlyList<SlackMessage> Messages);

/// <summary>The two reads of a workspace: the messages a search finds, and one thread whole.</summary>
internal sealed class SlackReads
{
    /// <summary>The most messages Slack gives in one search.</summary>
    public const int MaxLimit = 20;

    private readonly SlackClient slack;
    private readonly People people;
    private readonly MessageText texts;

    public SlackReads(SlackClient slack)
    {
        this.slack = slack;
        people = new People(slack);
        texts = new MessageText(people);
    }

    /// <summary>
    /// The messages that match <paramref name="query"/>, best first, in every kind of conversation the user can see:
    /// public and private channels, archived ones too, group DMs and DMs.
    /// </summary>
    public async Task<IReadOnlyList<FoundMessage>> Search(string query, int limit, CancellationToken cancel)
    {
        if (limit < 1 || limit > MaxLimit)
        {
            throw new PluginException($"limit is {limit}; it must be 1 to {MaxLimit}");
        }

        var search = new JsonObject
        {
            ["query"] = query,
            ["channel_types"] = new JsonArray("public_channel", "private_channel", "mpim", "im"),
            ["content_types"] = new JsonArray("messages"),
            ["include_bots"] = true,
            ["include_archived_channels"] = true,
            ["limit"] = limit,
        };
        using var answer = await slack.Search(search, cancel).ConfigureAwait(false);
        var results = Json.Field(answer.RootElement, "results");
        if (Json.Field(results, "messages").ValueKind != JsonValueKind.Array)
        {
            throw new PluginException("Slack answered the search with no list of messages, so it says nothing about what matches: try again");
        }

        var found = new List<FoundMessage>();
        foreach (var message in Json.Items(results, "messages"))
        {
            found.Add(await Found(message, cancel).ConfigureAwait(false));
        }

        return found;
    }

    /// <summary>
    /// The thread of the message <paramref name="asked"/> names, whole, by the id of its first message. A reply names
    /// its thread, so a link to a reply finds the thread it is in.
    /// </summary>
    // navarone: 0000320
    public async Task<SlackThread> Fetch(ThreadId asked, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(asked);
        var replies = await Replies(asked, cancel).ConfigureAwait(false);
        var first = replies[0];
        var root = asked with { Ts = Json.FirstText(first, "thread_ts", "ts") };
        if (Json.Text(first, "ts") != root.Ts)
        {
            replies = await Replies(root, cancel).ConfigureAwait(false);
        }

        var messages = new List<SlackMessage>();
        foreach (var reply in replies)
        {
            var from = await Sender(reply, cancel).ConfigureAwait(false);
            var text = await texts.Of(reply, cancel).ConfigureAwait(false);
            messages.Add(new SlackMessage(Date(Json.Text(reply, "ts")), from, text));
        }

        return new SlackThread(root.ToString(), messages);
    }

    /// <summary>Every message Slack gives for <paramref name="thread"/>, page by page, each once: a page may repeat the thread's first message.</summary>
    private async Task<List<JsonElement>> Replies(ThreadId thread, CancellationToken cancel)
    {
        var replies = new List<JsonElement>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var cursor = string.Empty;
        do
        {
            using var page = await Page(thread, cursor, replies.Count, cancel).ConfigureAwait(false);
            foreach (var message in Json.Items(page.RootElement, "messages"))
            {
                var isNew = seen.Add(Json.Text(message, "ts"));
                if (isNew)
                {
                    replies.Add(message.Clone());
                }
            }

            cursor = Json.Text(Json.Field(page.RootElement, "response_metadata"), "next_cursor");
        }
        while (cursor.Length > 0);

        if (replies.Count == 0)
        {
            throw new PluginException($"Slack has no message at {thread}");
        }

        return replies;
    }

    /// <summary>
    /// One page of <paramref name="thread"/>, after the <paramref name="read"/> messages of the pages before it. Every fetch
    /// starts at the first page, so a rate limit met on a later one is told as a thread too long for it, not as a wait.
    /// </summary>
    private async Task<JsonDocument> Page(ThreadId thread, string cursor, int read, CancellationToken cancel)
    {
        try
        {
            return await slack.Replies(thread, cursor, cancel).ConfigureAwait(false);
        }
        catch (PluginException limited) when (limited.SourceError == SlackClient.RateLimited && read > 0)
        {
            throw new PluginException($"the thread {thread} is too long for Slack's rate limit, about 5 pages of 100 messages a minute: Slack stopped after {read} messages, so none are shown. Another try starts at the first message and may stop at the same place", limited) { SourceError = limited.SourceError };
        }
    }

    private async Task<FoundMessage> Found(JsonElement message, CancellationToken cancel)
    {
        var ts = Json.Text(message, "message_ts");
        var channel = Json.Text(message, "channel_id");
        var from = Json.Text(message, "author_name");
        if (from.Length == 0)
        {
            from = await people.Name(Json.Text(message, "author_user_id"), cancel).ConfigureAwait(false);
        }

        var text = await texts.Plain(Json.Text(message, "content"), cancel).ConfigureAwait(false);
        return new FoundMessage(
            new ThreadId(channel, ThreadOf(message, ts)).ToString(),
            Date(ts),
            Json.FirstText(message, "channel_name", "channel_id"),
            from,
            text);
    }

    /// <summary>The timestamp of the thread a found message is in: the one it names, the one its permalink names, or its own.</summary>
    private static string ThreadOf(JsonElement message, string ts)
    {
        var named = Json.Text(message, "thread_ts");
        if (named.Length > 0)
        {
            return named;
        }

        var linked = ThreadId.OfLink(Json.Text(message, "permalink"));
        if (linked is not null)
        {
            return linked.Ts;
        }

        return ts;
    }

    /// <summary>Who sent <paramref name="message"/>: a person by name, or an app by the name it posts under.</summary>
    private async Task<string> Sender(JsonElement message, CancellationToken cancel)
    {
        var posted = Json.Text(message, "username");
        if (posted.Length > 0)
        {
            return posted;
        }

        var user = Json.Text(message, "user");
        if (user.Length > 0)
        {
            return await people.Name(user, cancel).ConfigureAwait(false);
        }

        var app = Json.Text(Json.Field(message, "bot_profile"), "name");
        if (app.Length > 0)
        {
            return app;
        }

        return Json.Text(message, "bot_id");
    }

    /// <summary>The moment of the Slack timestamp <paramref name="ts"/>, seconds since 1970 before its dot, in UTC.</summary>
    private static string Date(string ts)
    {
        var whole = ts.Split('.')[0];
        if (!long.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            throw new PluginException($"Slack sent a message with no timestamp, but \"{ts}\"");
        }

        return DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
    }
}
