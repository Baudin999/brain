using System.Text.RegularExpressions;
using System.Web;
using Brain.PluginKit;

namespace Brain.Slack;

/// <summary>
/// The id of a thread: Slack's own channel id and the timestamp of the thread's first message, written
/// <c>&lt;channel-id&gt;/&lt;thread-ts&gt;</c>, such as <c>C0123ABCDEF/1765789200.123456</c>. A brain ref carries it.
/// </summary>
internal sealed partial record ThreadId(string Channel, string Ts)
{
    private const string ThreadParameter = "thread_ts";
    private const string SlackHost = ".slack.com";

    /// <summary>
    /// The thread <paramref name="text"/> names: its id, or a link to one of its messages as Slack copies it. A link to a
    /// reply that does not name its thread gives the reply's own timestamp, which a fetch resolves.
    /// </summary>
    public static ThreadId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var id = Written().Match(text);
        if (id.Success)
        {
            return new ThreadId(id.Groups[1].Value, id.Groups[2].Value);
        }

        var linked = OfLink(text);
        if (linked is null)
        {
            throw new PluginException("what to fetch is neither a thread, <channel-id>/<thread-ts>, nor a link to a Slack message");
        }

        return linked;
    }

    /// <summary>The thread the message link <paramref name="link"/> points into, or null when it is no link to a Slack message.</summary>
    public static ThreadId? OfLink(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        if (!uri.Host.EndsWith(SlackHost, StringComparison.Ordinal))
        {
            return null;
        }

        var message = MessagePath().Match(uri.AbsolutePath);
        if (!message.Success)
        {
            return null;
        }

        var channel = message.Groups[1].Value;
        var thread = HttpUtility.ParseQueryString(uri.Query)[ThreadParameter];
        if (thread is not null && Timestamp().IsMatch(thread))
        {
            return new ThreadId(channel, thread);
        }

        return new ThreadId(channel, message.Groups[2].Value + "." + message.Groups[3].Value);
    }

    public override string ToString() => Channel + "/" + Ts;

    [GeneratedRegex(@"^([A-Z][A-Z0-9]+)/([0-9]+\.[0-9]+)\z")]
    private static partial Regex Written();

    [GeneratedRegex(@"^/archives/([A-Z][A-Z0-9]+)/p([0-9]+)([0-9]{6})/?\z")]
    private static partial Regex MessagePath();

    [GeneratedRegex(@"^[0-9]+\.[0-9]+\z")]
    private static partial Regex Timestamp();
}
