using System.Collections.Concurrent;
using Brain.PluginKit;

namespace Brain.Slack;

/// <summary>The names of the workspace's people, by user id. Each is asked of Slack once, for as long as the process runs.</summary>
internal sealed class People(SlackClient slack)
{
    private readonly ConcurrentDictionary<string, string> names = new(StringComparer.Ordinal);

    /// <summary>The name the user <paramref name="id"/> goes by, or the id itself for one Slack does not show to this user, or an empty id.</summary>
    public async Task<string> Name(string id, CancellationToken cancel)
    {
        if (id.Length == 0)
        {
            return id;
        }

        if (names.TryGetValue(id, out var known))
        {
            return known;
        }

        var name = await Ask(id, cancel).ConfigureAwait(false);
        names[id] = name;
        return name;
    }

    private async Task<string> Ask(string id, CancellationToken cancel)
    {
        try
        {
            using var answer = await slack.UserInfo(id, cancel).ConfigureAwait(false);
            var user = Json.Field(answer.RootElement, "user");
            var shown = Json.Text(Json.Field(user, "profile"), "display_name");
            if (shown.Length > 0)
            {
                return shown;
            }

            var named = Json.FirstText(user, "real_name", "name");
            if (named.Length > 0)
            {
                return named;
            }

            return id;
        }
        catch (PluginException unseen) when (unseen.SourceError is "user_not_found" or "user_not_visible")
        {
            return id;
        }
    }
}
