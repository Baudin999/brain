using Brain.PluginKit;

namespace Brain.Slack;

/// <summary>
/// One Slack workspace this server reads, by the name the user gave it at login, such as <c>mstr</c>. The name is
/// lowercase-hyphenated, so it is always one plain file name; a Workspace never holds any other.
/// </summary>
internal sealed class Workspace
{
    private Workspace(string name) => Name = name;

    public string Name { get; }

    /// <summary>The name an MCP client registers this workspace's server under, and the server gives itself.</summary>
    public string Server => "brain-slack-" + Name;

    /// <summary>The workspace named <paramref name="name"/>, refused when the name is not lowercase-hyphenated.</summary>
    public static Workspace Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!LocalName.IsValid(name))
        {
            throw new SlackException($"workspace \"{name}\" is not lowercase-hyphenated, such as work or client-one");
        }

        return new Workspace(name);
    }
}
