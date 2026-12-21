using System.Text.Json;

namespace Brain.Gmail;

/// <summary>The OAuth client the user created in Google Cloud: a Desktop app client, read from the JSON Google lets him download.</summary>
internal sealed record OAuthClient(string Id, string Secret)
{
    public static OAuthClient Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new GmailException($"no OAuth client file at {path}");
        }

        var installed = Installed(path);
        if (installed is null)
        {
            throw new GmailException($"{path} is not a Desktop app OAuth client: create one of type Desktop app and download its JSON");
        }

        var id = installed.Value.TryGetProperty("client_id", out var idValue) ? idValue.GetString() : null;
        var secret = installed.Value.TryGetProperty("client_secret", out var secretValue) ? secretValue.GetString() : null;
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret))
        {
            throw new GmailException($"{path} has no client_id or client_secret");
        }

        return new OAuthClient(id, secret);
    }

    /// <summary>The <c>installed</c> object a Desktop app client's JSON holds, or null when the file holds none.</summary>
    private static JsonElement? Installed(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!document.RootElement.TryGetProperty("installed", out var installed))
            {
                return null;
            }

            return installed.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
