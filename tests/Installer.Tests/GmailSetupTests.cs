using System.Net;
using System.Runtime.Versioning;
using Brain.Gmail;
using Brain.Gmail.Tests;

namespace BrainInstaller.Tests;

/// <summary>
/// The guided Gmail setup through the installer's commands, against a fake Google: the browser that opens Google's
/// consent page answers on the loopback redirect as Google would, and every refusal Google gives is one the test
/// queues. brain and the server count as built, so a working connection registers at once.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class GmailSetupTests : IDisposable
{
    private const string ClientJson = """{"installed":{"client_id":"client-id","client_secret":"client-secret","redirect_uris":["http://localhost"]}}""";
    private const string Address = "me@example.com";
    private const string Activation = "https://console.developers.google.com/apis/api/gmail.googleapis.com/overview?project=1";

    private readonly TempMachine temp = new();
    private readonly FakeMachine machine = new();
    private readonly FakeGoogle google = new();
    private readonly HttpClient http;
    private readonly AccountStore store;
    private readonly Setup setup;

    public GmailSetupTests()
    {
        http = new HttpClient(google, disposeHandler: false);
        store = new AccountStore(temp.Tokens);
        foreach (var built in new[] { Path.Combine("cache", "publish", "brain"), Path.Combine("cache", "plugins", "gmail", "brain-gmail") })
        {
            var path = Path.Combine(temp.Checkout, built);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Empty);
        }

        Directory.CreateDirectory(temp.Data);
        var gmail = new GmailConnections(store, http, TimeProvider.System, machine, () => { });
        var options = new InstallerOptions(temp.Choices, Publish: false, new InstallChoices { Data = temp.Data });
        setup = new Setup(temp.At, temp.Root, temp.Checkout, new ChoicesFile(temp.Choices), options, machine, gmail, TimeProvider.System, () => { });
    }

    private string Server => Path.Combine(temp.Checkout, "cache", "plugins", "gmail", "brain-gmail");

    public void Dispose()
    {
        http.Dispose();
        google.Dispose();
        machine.Dispose();
        temp.Dispose();
    }

    [Fact]
    public void ANewConnectionWalksThroughCreatingItsOwnClientFirst()
    {
        Execute("gmail-add", ("name", "work"));

        var connection = Connection("work");
        Execute("gmail-console", ("step", "client"));

        Assert.Equal("client", connection.Step);
        Assert.Equal("gmail-work", connection.Scheme);
        Assert.Equal("brain-gmail-work", connection.Server);
        Assert.False(connection.HasClient);
        Assert.Equal(["project", "api", "consent", "scope", "client"], setup.View().Gmail.Console.Select(step => step.Id));
        Assert.Equal("https://console.cloud.google.com/auth/clients/create", Assert.Single(machine.Opened).AbsoluteUri);
    }

    [Fact]
    public void ALoginReadsTheAddressStoresItBesideTheTokenAndRegistersAWorkingConnection()
    {
        Consents();
        Works();

        Connect("work");

        var connection = Connection("work");
        Assert.Equal(GmailConnections.Working, connection.Health);
        Assert.Equal(Address, connection.Address);
        Assert.True(connection.Registered);
        Assert.Equal(Address, store.Load(Account.Parse("work")).Address);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.PathOf(Account.Parse("work"))));
        Assert.Contains(machine.Opened, page => page.Host == "accounts.google.com");
        Assert.Contains($"claude mcp add --scope user brain-gmail-work -- {Server} serve work", machine.Commands);
        Assert.Contains("brain connector add gmail-work brain-gmail-work", machine.Commands);
        Assert.Equal(temp.Data, machine.Runs.Single(run => run.Args[0] == "connector").Variables["BRAIN_HOME"]);
        Assert.DoesNotContain("client-secret", File.Exists(temp.Choices) ? File.ReadAllText(temp.Choices) : string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void AConnectionRegisteredTheSameAlreadyIsSkipped()
    {
        store.Save(Account.Parse("work"), new StoredAccount("client-id", "client-secret", "refresh-1", Address));
        var registered = $$$$"""{"mcpServers":{"brain-gmail-work":{"type":"stdio","command":"{{{{Server}}}}","args":["serve","work"]}}}""";
        File.WriteAllText(Path.Combine(temp.Root, ".claude.json"), registered);
        Directory.CreateDirectory(temp.At.ClaudeHome);
        File.WriteAllText(Path.Combine(temp.At.ClaudeHome, ".claude.json"), registered);
        File.WriteAllText(Path.Combine(temp.Data, "connectors.tsv"), "scheme\tserver\ngmail-work\tbrain-gmail-work\n");
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "threads", """{"threads":[]}""");

        Execute("gmail-check", ("name", "work"));

        Assert.True(Connection("work").Registered);
        Assert.Empty(machine.Runs);
        Assert.Contains(setup.View().Log, line => line.StartsWith("skipped    claude mcp brain-gmail-work", StringComparison.Ordinal));
        Assert.Contains(setup.View().Log, line => line.StartsWith("skipped    brain connector gmail-work", StringComparison.Ordinal));
    }

    [Fact]
    public void AGmailApiNotEnabledOpensThePageThatEnablesItAndDoneTriesAgain()
    {
        Consents();
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "profile", Disabled(), HttpStatusCode.Forbidden);

        Connect("work");
        var refused = Connection("work");
        Works();
        Execute("gmail-done", ("name", "work"));

        Assert.Equal("api-disabled", refused.Health);
        Assert.Equal("api", refused.Step);
        Assert.Equal(Activation, refused.FixPage);
        Assert.Contains(machine.Opened, page => page.AbsoluteUri == Activation);
        Assert.False(refused.Registered);
        Assert.Equal(GmailConnections.Working, Connection("work").Health);
        Assert.True(Connection("work").Registered);
    }

    [Fact]
    public void AReadOnlyScopeNotGrantedRunsTheConsentAgainOnDone()
    {
        Consents();
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "profile", $$"""{"emailAddress":"{{Address}}"}""");
        google.Answer(FakeGoogle.Gmail + "threads", Refusal(403, "Request had insufficient authentication scopes.", "ACCESS_TOKEN_SCOPE_INSUFFICIENT"), HttpStatusCode.Forbidden);

        Connect("work");
        var refused = Connection("work");
        Consents();
        Works();
        Execute("gmail-done", ("name", "work"));

        Assert.Equal("scope-missing", refused.Health);
        Assert.Equal("login", refused.Step);
        Assert.Equal(2, machine.Opened.Count(page => page.Host == "accounts.google.com"));
        Assert.Equal(GmailConnections.Working, Connection("work").Health);
    }

    [Fact]
    public void ARevokedTokenLogsInAgainOnDone()
    {
        store.Save(Account.Parse("work"), new StoredAccount("client-id", "client-secret", "refresh-0", Address));
        google.Answer(FakeGoogle.Token, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""", HttpStatusCode.BadRequest);

        Execute("gmail-check", ("name", "work"));
        var refused = Connection("work");
        Consents();
        Works();
        Execute("gmail-done", ("name", "work"));

        Assert.Equal("token-revoked", refused.Health);
        Assert.Equal("login", refused.Step);
        Assert.Equal(GmailConnections.Working, Connection("work").Health);
        Assert.Equal("refresh-1", store.Load(Account.Parse("work")).RefreshToken);
    }

    [Fact]
    public void ASecondNameForTheSameAddressIsRefusedAndItsTokenGoes()
    {
        store.Save(Account.Parse("private"), new StoredAccount("client-id", "client-secret", "refresh-p", Address));
        Consents();
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "profile", $$"""{"emailAddress":"{{Address}}"}""");

        Execute("gmail-add", ("name", "work"));
        Execute("gmail-login", ("name", "work"));

        var connection = Connection("work");
        Assert.Equal("duplicate", connection.Health);
        Assert.Contains("is connected as private already", connection.Detail, StringComparison.Ordinal);
        Assert.False(store.Has(Account.Parse("work")));
        Assert.True(store.Has(Account.Parse("private")));
        Assert.DoesNotContain(machine.Commands, command => command.StartsWith("claude", StringComparison.Ordinal));
    }

    [Fact]
    public void ANameThatIsNotLowercaseHyphenatedOrTakenIsRefused()
    {
        Execute("gmail-add", ("name", "work"));

        Assert.Throws<InstallerException>(() => Execute("gmail-add", ("name", "Work Mail")));
        Assert.Throws<InstallerException>(() => Execute("gmail-add", ("name", "work")));
        Assert.Throws<InstallerException>(() => Execute("gmail-client", ("name", "work"), ("json", """{"web":{}}""")));
    }

    [Fact]
    public void ALaterConnectionTakesTheClientOfOneLoggedInBefore()
    {
        store.Save(Account.Parse("private"), new StoredAccount("client-id", "client-secret", "refresh-p", "p@example.com"));

        Execute("gmail-add", ("name", "work"));

        Assert.True(Connection("work").HasClient);
        Assert.Equal("login", Connection("work").Step);
    }

    /// <summary>Adds the connection, gives it the client and logs it in.</summary>
    private void Connect(string name)
    {
        Execute("gmail-add", ("name", name));
        Execute("gmail-client", ("name", name), ("json", ClientJson));
        Execute("gmail-login", ("name", name));
    }

    /// <summary>Google grants read-only mail to the next consent.</summary>
    private void Consents() =>
        google.Answer(FakeGoogle.Token, $$"""{"access_token":"a","expires_in":3600,"refresh_token":"refresh-1","scope":"{{GoogleOAuth.Scope}}"}""");

    /// <summary>The next check finds the account working: the token refreshes, the profile names it and a read goes through.</summary>
    private void Works()
    {
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "profile", $$"""{"emailAddress":"{{Address}}"}""");
        google.Answer(FakeGoogle.Gmail + "threads", """{"threads":[]}""");
    }

    private static string Disabled() => $$$"""
        {"error":{"code":403,"message":"Gmail API has not been used in project 1 before or it is disabled. Enable it by visiting {{{Activation}}} then retry.",
          "status":"PERMISSION_DENIED","errors":[{"reason":"accessNotConfigured"}],
          "details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"SERVICE_DISABLED","metadata":{"activationUrl":"{{{Activation}}}"}}]}}
        """;

    private static string Refusal(int code, string message, string reason) => $$$"""
        {"error":{"code":{{{code}}},"message":"{{{message}}}","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"{{{reason}}}"}]}}
        """;

    private ConnectionView Connection(string name) => setup.View().Gmail.Connections.Single(connection => connection.Name == name);

    private void Execute(string name, params (string Name, string Value)[] args)
    {
        setup.Execute(new InstallerCommand(name, args.ToDictionary(arg => arg.Name, arg => arg.Value)), CancellationToken.None);
        setup.Running.GetAwaiter().GetResult();
        foreach (var redirect in machine.Redirects)
        {
            redirect.GetAwaiter().GetResult().Dispose();
        }

        machine.Redirects.Clear();
    }
}
