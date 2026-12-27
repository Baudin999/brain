using System.Text.Json;
using Brain.Plugins;

namespace Brain.Messages;

/// <summary>A message as brain-slack's search lists it, with the id of the thread it is in: untrusted Slack content.</summary>
internal sealed record FoundMessage(string Thread, string Date, string Channel, string From, string Text);

/// <summary>One message of a thread as brain-slack prints it: untrusted Slack content.</summary>
internal sealed record SlackMessage(string Date, string From, string Text);

/// <summary>One thread as brain-slack prints it, its messages oldest first.</summary>
internal sealed record SlackThread(string Id, IReadOnlyList<SlackMessage> Messages);

/// <summary>
/// Reads a Slack workspace through the brain-slack plugin, whose commands <c>search</c> and <c>fetch</c> print Slack as
/// JSON. <c>plugin</c> is the program beside brain, or null when it is not built.
/// </summary>
// navarone: 0000312
internal static class SlackThreads
{
    /// <summary>
    /// The workspace <c>acme</c> is read through the scheme <c>slack-acme</c>, whose server is <c>brain-slack-acme</c>.
    /// </summary>
    public static readonly PluginSource Source = new(
        "brain-slack",
        "brain slack",
        "Slack",
        "workspace",
        "cache/plugins/slack/brain-slack login <workspace> logs one in, and brain connector add slack-<workspace> brain-slack-<workspace> registers it");

    /// <summary>The messages that match <paramref name="query"/>, best first, as many as <paramref name="limit"/> says, as typed: the plugin refuses one outside 1 to 20.</summary>
    public static IReadOnlyList<FoundMessage> Search(string? plugin, string workspace, string query, string limit) =>
        Source.Read(plugin, "search", workspace, [query, limit], "messages", Found);

    /// <summary>The thread of <paramref name="workspace"/> that <paramref name="thread"/> names, its id or a message link, whole.</summary>
    public static SlackThread Fetch(string? plugin, string workspace, string thread) =>
        Source.Read(plugin, "fetch", workspace, [thread], "a thread", Thread);

    private static List<FoundMessage> Found(JsonElement root)
    {
        var found = new List<FoundMessage>();
        foreach (var message in root.EnumerateArray())
        {
            found.Add(new FoundMessage(
                PluginSource.Text(message, "thread"),
                PluginSource.Text(message, "date"),
                PluginSource.Text(message, "channel"),
                PluginSource.Text(message, "from"),
                PluginSource.Text(message, "text")));
        }

        return found;
    }

    private static SlackThread Thread(JsonElement root)
    {
        var messages = new List<SlackMessage>();
        foreach (var message in root.GetProperty("messages").EnumerateArray())
        {
            messages.Add(new SlackMessage(
                PluginSource.Text(message, "date"),
                PluginSource.Text(message, "from"),
                PluginSource.Text(message, "text")));
        }

        return new SlackThread(PluginSource.Text(root, "id"), messages);
    }
}
