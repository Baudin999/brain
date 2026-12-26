using System.Text;
using Brain.PluginKit;

namespace Brain.Slack.Tests;

public sealed class CliTests : IDisposable
{
    private readonly TempWorkspaces temp = new();
    private readonly FakeSlack slack = new();
    private readonly StringWriter err = new();
    private readonly MemoryStream output = new();

    public void Dispose()
    {
        output.Dispose();
        err.Dispose();
        slack.Dispose();
        temp.Dispose();
    }

    private string Printed => Encoding.UTF8.GetString(output.ToArray());

    [Fact]
    public async Task ALoginChecksTheTokenOnStdinAndStoresItForTheUserAlone()
    {
        slack.Answer("auth.test", """{"ok":true,"team":"Example","user":"kelk"}""");

        var exit = await Run(TempWorkspaces.Token + "\n", "login", "mstr");

        var path = temp.Store.PathOf(TempWorkspaces.Mstr);
        Assert.Equal(0, exit);
        Assert.Equal($"brain-slack: workspace mstr is logged in to Example as kelk; its token is in {path}\n", err.ToString());
        Assert.Equal(TempWorkspaces.Token, temp.Store.Load(TempWorkspaces.Mstr).Value);
        Assert.Equal("Bearer " + TempWorkspaces.Token, Assert.Single(slack.Requests).Request.Headers.Authorization!.ToString());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(temp.Store.Directory));
        }
    }

    [Fact]
    public async Task ALoginLeavesBrainsOwnConfigFolderAsItIs()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var config = Path.Combine(temp.Root, "brain");
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        Directory.CreateDirectory(config);
        File.SetUnixFileMode(config, mode);
        await File.WriteAllTextAsync(Path.Combine(config, "install.json"), "{}");
        slack.Answer("auth.test", """{"ok":true}""");

        await Run(TempWorkspaces.Token, "login", "mstr");

        Assert.Equal(mode, File.GetUnixFileMode(config));
        Assert.Equal("{}", await File.ReadAllTextAsync(Path.Combine(config, "install.json")));
    }

    [Fact]
    public void TheTokensGoUnderBrainsConfigFolder()
    {
        Assert.EndsWith(Path.Combine("brain", "slack"), WorkspaceStore.ForUser().Directory, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("xoxb-1-2-madeup")]
    [InlineData("xapp-1-A1-2-madeup")]
    [InlineData("xoxe.xoxp-1-madeup")]
    [InlineData("xoxp-madeup and more")]
    [InlineData("xoxp-")]
    [InlineData("")]
    [InlineData(null)]
    public async Task ALoginRefusesAnyTokenThatIsNotAUserTokenWithoutShowingIt(string? token)
    {
        var exit = await Run(token, "login", "mstr");

        Assert.Equal(1, exit);
        Assert.Contains("stdin holds no Slack user token", err.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("madeup", err.ToString(), StringComparison.Ordinal);
        Assert.Empty(slack.Requests);
        Assert.False(Directory.Exists(temp.Store.Directory));
    }

    [Fact]
    public async Task ATokenGivenAsAnArgumentIsRefusedAndNotShown()
    {
        var exit = await Run(null, "login", "mstr", TempWorkspaces.Token);

        Assert.Equal(2, exit);
        Assert.StartsWith("usage:", err.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("madeup", err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATokenSlackRefusesIsNotStoredOrShown()
    {
        slack.Answer("auth.test", """{"ok":false,"error":"invalid_auth"}""");

        var exit = await Run(TempWorkspaces.Token, "login", "mstr");

        Assert.Equal(PluginException.LoggedOutExit, exit);
        Assert.Equal("brain-slack: Slack refused the token of workspace mstr (invalid_auth): run brain-slack login mstr again\n", err.ToString());
        Assert.False(Directory.Exists(temp.Store.Directory));
    }

    [Theory]
    [InlineData("Mstr")]
    [InlineData("../mstr")]
    [InlineData("mstr\n")]
    [InlineData("")]
    public async Task AWorkspaceThatIsNotLowercaseHyphenatedIsRefused(string name)
    {
        var exit = await Run(TempWorkspaces.Token, "login", name);

        Assert.Equal(1, exit);
        Assert.Contains("is not lowercase-hyphenated", err.ToString(), StringComparison.Ordinal);
        Assert.Empty(slack.Requests);
    }

    [Theory]
    [InlineData("xoxp-1-2-3-madeup")]
    [InlineData("xoxp-1-2-3-MadeUp")]
    [InlineData("XOXB-1-madeup")]
    [InlineData("xapp-1-a1-2-madeup")]
    [InlineData("xoxe.xoxp-1-madeup")]
    [InlineData(" 'xoxp-1-madeup")]
    public async Task ATokenGivenAsTheWorkspaceIsRefusedAndNotShown(string token)
    {
        foreach (var command in new[] { "login", "serve" })
        {
            Assert.Equal(1, await Run(TempWorkspaces.Token, command, token));
        }

        Assert.Equal(1, await Run(null, "search", token, "hi", "5"));
        Assert.Equal(1, await Run(null, "fetch", token, "C1/1.2"));
        Assert.Equal(1, await Run(null, "fetch", "mstr", token));
        Assert.Equal(1, await Run(null, "search", "mstr", "hi", token));
        Assert.Contains("the workspace's name is a Slack token", err.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("madeup", err.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(slack.Requests);
        Assert.False(Directory.Exists(temp.Store.Directory));
    }

    [Fact]
    public async Task ASearchPrintsJsonForBrain()
    {
        temp.LoggedIn();
        slack.Answer("assistant.search.context", """
            {"ok":true,"results":{"messages":[{"author_name":"Anna","channel_id":"C1","channel_name":"mstr","message_ts":"1765789200.000100","content":"Hi"}]}}
            """);

        var exit = await Run(null, "search", "mstr", "hi", "5");

        Assert.Equal(0, exit);
        Assert.Equal("""[{"thread":"C1/1765789200.000100","date":"2025-12-15 09:00 UTC","channel":"mstr","from":"Anna","text":"Hi"}]""", Printed);
    }

    [Fact]
    public async Task AFetchPrintsJsonForBrain()
    {
        temp.LoggedIn();
        slack
            .Answer("conversations.replies", """{"ok":true,"messages":[{"user":"U1","ts":"1765789200.000100","text":"Hi"}]}""")
            .Person("U1", "Anna");

        var exit = await Run(null, "fetch", "mstr", "C1/1765789200.000100");

        Assert.Equal(0, exit);
        Assert.Equal("""{"id":"C1/1765789200.000100","messages":[{"date":"2025-12-15 09:00 UTC","from":"Anna","text":"Hi"}]}""", Printed);
    }

    [Theory]
    [InlineData("search", "hi", "5")]
    [InlineData("fetch", "C1/1.2")]
    public async Task AReadWithNoLoginExits3AndSaysHowToLogIn(string command, params string[] rest)
    {
        var exit = await Run(null, [command, "mstr", .. rest]);

        Assert.Equal(PluginException.LoggedOutExit, exit);
        Assert.Equal("brain-slack: workspace mstr has no token: run brain-slack login mstr\n", err.ToString());
        Assert.Empty(slack.Requests);
    }

    [Theory]
    [InlineData("""{"token":"xoxb-madeup"}""")]
    [InlineData("""{}""")]
    [InlineData("null")]
    [InlineData("xoxp-madeup")]
    public async Task ATokenFileWithNoUserTokenIsNoLogin(string text)
    {
        Directory.CreateDirectory(temp.Store.Directory);
        await File.WriteAllTextAsync(temp.Store.PathOf(TempWorkspaces.Mstr), text);

        var exit = await Run(null, "fetch", "mstr", "C1/1.2");

        Assert.Equal(PluginException.LoggedOutExit, exit);
        Assert.Contains("holds no user token", err.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("madeup", err.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0", "limit is 0; it must be 1 to 20")]
    [InlineData("21", "limit is 21; it must be 1 to 20")]
    [InlineData("many", "the limit is not a number of 1 to 20")]
    public async Task ALimitOutside1To20IsRefusedBeforeCallingSlack(string limit, string said)
    {
        temp.LoggedIn();

        var exit = await Run(null, "search", "mstr", "hi", limit);

        Assert.Equal((1, "brain-slack: " + said + "\n"), (exit, err.ToString()));
        Assert.Empty(slack.Requests);
    }

    private Task<int> Run(string? stdin, params string[] args) =>
        Cli.Run(args, temp.Store, () => stdin, output, err, CancellationToken.None, slack);
}
