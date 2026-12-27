using System.Text.RegularExpressions;
using Brain.PluginKit;

namespace Brain.Slack;

/// <summary>
/// One Slack workspace this server reads, by the name the user gave it at login, such as <c>acme</c>. The name is
/// lowercase-hyphenated, so it is always one plain file name; a Workspace never holds any other.
/// </summary>
internal sealed partial class Workspace
{
    private Workspace(string name) => Name = name;

    public string Name { get; }

    /// <summary>The name an MCP client registers this workspace's server under, and the server gives itself.</summary>
    public string Server => "brain-slack-" + Name;

    /// <summary>The workspace named <paramref name="name"/>, refused when the name is not lowercase-hyphenated, or is a token pasted in its place, which is not repeated.</summary>
    public static Workspace Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (SlackToken().IsMatch(name))
        {
            throw new PluginException("the workspace's name is a Slack token: give a name of your own, such as work, and the token on stdin");
        }

        if (!LocalName.IsValid(name))
        {
            throw new PluginException($"workspace \"{name}\" is not lowercase-hyphenated, such as work or client-one");
        }

        return new Workspace(name);
    }

    /// <summary>The start of every kind of Slack token, in any case, also behind a stray quote or space.</summary>
    [GeneratedRegex(@"^\W*(xox[a-z][-.]|xapp-)", RegexOptions.IgnoreCase)]
    private static partial Regex SlackToken();
}
