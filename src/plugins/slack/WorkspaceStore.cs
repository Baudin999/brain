using System.Text.Json;
using System.Text.Json.Serialization;
using Brain.PluginKit;

namespace Brain.Slack;

/// <summary>What the file of one workspace holds.</summary>
internal sealed class StoredWorkspace
{
    public string? Token { get; init; }
}

/// <summary>The workspace file's JSON, generated at build time, so a Native AOT build reads and writes it too.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(StoredWorkspace))]
internal sealed partial class WorkspaceJson : JsonSerializerContext;

/// <summary>The workspaces' user tokens, one file per workspace, readable only by the user.</summary>
internal sealed class WorkspaceStore
{
    private readonly PrivateFiles files;

    public WorkspaceStore(string directory) => files = new PrivateFiles(directory);

    public string Directory => files.Directory;

    /// <summary>The store under <c>${XDG_CONFIG_HOME:-~/.config}/brain/slack</c>.</summary>
    public static WorkspaceStore ForUser() => new(PrivateFiles.UnderConfig(Path.Combine("brain", "slack")));

    public string PathOf(Workspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        return files.PathOf(workspace.Name);
    }

    /// <summary>The token of <paramref name="workspace"/>, or a failure that says how to log it in when it has none.</summary>
    public UserToken Load(Workspace workspace)
    {
        var path = PathOf(workspace);
        if (!File.Exists(path))
        {
            throw new PluginException($"workspace {workspace.Name} has no token: run brain-slack login {workspace.Name}") { LoggedOut = true };
        }

        var token = UserToken.Read(Read(path)?.Token);
        if (token is null)
        {
            throw new PluginException($"the token file {path} holds no user token: run brain-slack login {workspace.Name} again") { LoggedOut = true };
        }

        return token;
    }

    /// <summary>Keeps <paramref name="token"/> as the login of <paramref name="workspace"/>, in place of the one it had.</summary>
    public void Save(Workspace workspace, UserToken token)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(token);
        var stored = new StoredWorkspace { Token = token.Value };
        files.Write(workspace.Name, JsonSerializer.Serialize(stored, WorkspaceJson.Default.StoredWorkspace));
    }

    private static StoredWorkspace? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), WorkspaceJson.Default.StoredWorkspace);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
