using System.Text.Json;
using System.Text.RegularExpressions;
using Brain.PluginKit;

namespace Brain.Gmail;

/// <summary>
/// The OAuth client the user created in Google Cloud: a Desktop app client, read from the JSON Google lets him download
/// or from its ID and secret as he copied them. <see cref="Project"/> is the Cloud project the JSON names, or null.
/// </summary>
internal sealed partial record OAuthClient(string Id, string Secret, string? Project = null)
{
    public static OAuthClient Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new PluginException($"no OAuth client file at {path}");
        }

        return Parse(File.ReadAllText(path), path);
    }

    /// <summary>The client in <paramref name="json"/>, the JSON Google lets the user download, which <paramref name="source"/> names.</summary>
    public static OAuthClient Parse(string json, string source)
    {
        var installed = Installed(json);
        if (installed is null)
        {
            throw new PluginException($"{source} is not a Desktop app OAuth client: create one of type Desktop app and download its JSON");
        }

        var id = Text(installed.Value, "client_id");
        var secret = Text(installed.Value, "client_secret");
        var project = Text(installed.Value, "project_id");
        if (string.IsNullOrEmpty(project))
        {
            project = null;
        }

        return Checked(id, secret, project, source);
    }

    /// <summary>The client of <paramref name="id"/> and <paramref name="secret"/>, as the user copied them from the Clients page.</summary>
    public static OAuthClient Pasted(string id, string secret)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(secret);
        return Checked(id.Trim(), secret.Trim(), null, "the client you pasted");
    }

    /// <summary>
    /// The client, refused before any login when its ID is not a Google client ID or its secret is empty or a
    /// placeholder, such as the <c>&lt;your client id&gt;</c> of a template: Google would only answer invalid_client.
    /// </summary>
    private static OAuthClient Checked(string? id, string? secret, string? project, string source)
    {
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret))
        {
            throw new PluginException($"{source} has no client ID or client secret");
        }

        if (!ClientIdShape().IsMatch(id))
        {
            throw new PluginException($"{source} has the client ID \"{id}\", which is not a Google client ID: copy the one on the Clients page of your project, digits, a dash and more, ending in .apps.googleusercontent.com");
        }

        if (!SecretShape().IsMatch(secret))
        {
            throw new PluginException($"{source} has a client secret that is a placeholder or holds spaces: copy the secret on the Clients page of your project");
        }

        return new OAuthClient(id, secret, project);
    }

    private static string? Text(JsonElement installed, string name)
    {
        if (!installed.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    /// <summary>The <c>installed</c> object a Desktop app client's JSON holds, or null when it holds none.</summary>
    private static JsonElement? Installed(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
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

    [GeneratedRegex(@"^[0-9]+-[a-z0-9]+\.apps\.googleusercontent\.com$")]
    private static partial Regex ClientIdShape();

    [GeneratedRegex(@"^[^\s<>]+$")]
    private static partial Regex SecretShape();
}
