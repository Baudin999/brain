using System.Text.RegularExpressions;

namespace Brain.Gmail;

/// <summary>
/// One Gmail account this server reads, by the name the user gave it at login, such as <c>work</c>. The name is
/// lowercase-hyphenated, so it is always one plain file name; an Account never holds any other.
/// </summary>
internal sealed partial class Account
{
    private Account(string name) => Name = name;

    public string Name { get; }

    /// <summary>The name an MCP client registers this account's server under, and the server gives itself.</summary>
    public string Server => "brain-gmail-" + Name;

    /// <summary>The account named <paramref name="name"/>, refused when the name is not lowercase-hyphenated.</summary>
    public static Account Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!LowercaseHyphenated().IsMatch(name))
        {
            throw new GmailException($"account \"{name}\" is not lowercase-hyphenated, such as work or private-mail");
        }

        return new Account(name);
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex LowercaseHyphenated();
}
