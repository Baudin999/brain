using System.Text.RegularExpressions;

namespace Brain.Slack;

/// <summary>
/// A Slack user token, which starts with <c>xoxp-</c>. It is no other kind: a bot token sees other channels than the
/// user does, and an app token reads nothing. Its text form hides it, so no message or log can show it by accident.
/// </summary>
internal sealed partial class UserToken
{
    private UserToken(string value) => Value = value;

    /// <summary>The token itself, for the Authorization header and the token file only.</summary>
    public string Value { get; }

    /// <summary>The user token in <paramref name="text"/>, or null when it is anything else.</summary>
    public static UserToken? Read(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var trimmed = text.Trim();
        if (!Shape().IsMatch(trimmed))
        {
            return null;
        }

        return new UserToken(trimmed);
    }

    public override string ToString() => "a Slack user token";

    [GeneratedRegex(@"^xoxp-[A-Za-z0-9-]+\z")]
    private static partial Regex Shape();
}
