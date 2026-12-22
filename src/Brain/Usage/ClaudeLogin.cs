using System.Text.Json;
using Brain.Children;

namespace Brain.Usage;

/// <summary>
/// The Anthropic login Claude Code runs on now, as <c>~/.claude.json</c> names it under <c>oauthAccount</c>: its account
/// and organization, as one id the way <see cref="SessionRecord.LoginOf"/> makes it, and its email address, which names
/// it. Only the login in use now is named there; every other is known by its ids alone.
/// </summary>
internal sealed record ClaudeLogin(string Account, string Name)
{
    private const string File = ".claude.json";

    /// <summary>The login the user whose home is <paramref name="userHome"/> is signed in with, or null when the file names none or does not read.</summary>
    public static ClaudeLogin? Of(string userHome)
    {
        var path = Path.Combine(userHome, File);
        if (!System.IO.File.Exists(path))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            return Read(document.RootElement);
        }
        catch (Exception unread) when (unread is JsonException or IOException)
        {
            return null;
        }
    }

    private static ClaudeLogin? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("oauthAccount", out var login) || login.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var account = ClaudeStream.Text(login, "accountUuid");
        if (account.Length == 0)
        {
            return null;
        }

        var name = ClaudeStream.Text(login, "emailAddress");
        if (name.Length == 0)
        {
            name = ClaudeStream.Text(login, "displayName");
        }

        return new ClaudeLogin(SessionRecord.LoginOf(account, ClaudeStream.Text(login, "organizationUuid")), name);
    }


}
