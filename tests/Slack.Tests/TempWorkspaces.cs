namespace Brain.Slack.Tests;

/// <summary>A workspace store in a temp directory, removed with the test. Its token is made up.</summary>
internal sealed class TempWorkspaces : IDisposable
{
    public const string Token = "xoxp-1-2-3-madeup";

    public TempWorkspaces()
    {
        Root = Directory.CreateTempSubdirectory("brain-slack-").FullName;
        Store = new WorkspaceStore(Path.Combine(Root, "brain", "slack"));
    }

    public static Workspace Acme { get; } = Workspace.Parse("acme");

    public string Root { get; }

    public WorkspaceStore Store { get; }

    /// <summary>The store with the workspace acme logged in.</summary>
    public WorkspaceStore LoggedIn()
    {
        Store.Save(Acme, UserToken.Read(Token)!);
        return Store;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
