using System.Text.Json;
using Brain.Children;

namespace Brain.Usage;

/// <summary>
/// The Anthropic login Claude Code runs on now, as its <c>.claude.json</c> names it under <c>oauthAccount</c>: its
/// account and organization, as one id the way <see cref="SessionRecord.LoginOf"/> makes it, and its email address,
/// which names it. Only the login in use now is named there; every other is known by its ids alone.
/// </summary>
internal sealed record ClaudeLogin(string Account, string Name)
{
    /// <summary>The login Claude Code's state file <paramref name="path"/> names, or null when it names none or does not read.</summary>
    public static ClaudeLogin? Of(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return Read(document.RootElement);
        }
        catch (Exception unread) when (unread is JsonException or IOException)
        {
            return null;
        }
    }

    private static ClaudeLogin? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!root.TryGetProperty("oauthAccount", out var login))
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

        var organization = ClaudeStream.Text(login, "organizationUuid");
        return new ClaudeLogin(SessionRecord.LoginOf(account, organization), name);
    }
}
