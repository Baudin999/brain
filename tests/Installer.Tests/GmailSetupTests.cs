using System.Net;
using System.Runtime.Versioning;
using System.Web;
using Brain.Code;
using Brain.Gmail;
using Brain.Gmail.Tests;

namespace BrainInstaller.Tests;

/// <summary>
/// The guided Gmail setup through the installer's commands, against a fake Google: the browser that opens Google's
/// consent page answers on the loopback redirect as Google would, and every refusal Google gives is one the test
/// queues. brain and the server count as built, so a working connection registers at once, and claude and brain
/// register as Claude Code and brain do. The user's connection is
/// work, for the account me@example.com, with its client in the Cloud project example-project-123456.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class GmailSetupTests : IDisposable
{
    private const string ClientId = "123456789012-abc123.apps.googleusercontent.com";
    private const string ClientJson = """{"installed":{"client_id":"123456789012-abc123.apps.googleusercontent.com","project_id":"example-project-123456","client_secret":"GOCSPX-secret","redirect_uris":["http://localhost"]}}""";
    private const string Address = "me@example.com";
    private const string Project = "example-project-123456";
    private const string AsAccount = "authuser=me%40example.com";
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
        store = new AccountStore(temp.Tokens, temp.FormerTokens);
        foreach (var built in new[] { Path.Combine("cache", "publish", "brain"), Path.Combine("cache", "plugins", "gmail", "brain-gmail") })
        {
            var path = Path.Combine(temp.Checkout, built);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Empty);
        }

        Directory.CreateDirectory(temp.Data);
        machine.ClaudeState = ClaudeFiles.StateFile(temp.Root, temp.At.ClaudeHome);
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
    public void ANewConnectionWalksThroughCreatingItsOwnClientInItsProjectAsItsAccount()
    {
        Add("work");

        var connection = Connection("work");
        Execute("gmail-console", ("name", "work"), ("page", "client"));
        Execute("gmail-console", ("name", "work"), ("page", "project"));

        Assert.Equal("client", connection.Step);
        Assert.Equal("gmail-work", connection.Scheme);
        Assert.Equal("brain-gmail-work", connection.Server);
        Assert.Null(connection.ClientId);
        Assert.Equal(["done", "next", "todo", "todo", "todo"], connection.Stages.Select(stage => stage.State));
        Assert.Equal(["api", "consent", "scope", "client"], connection.Console.Select(step => step.Id));
        Assert.All(connection.Console, step => Assert.EndsWith($"?{AsAccount}&project={Project}", step.Page, StringComparison.Ordinal));
        Assert.Equal($"https://console.cloud.google.com/auth/clients/create?{AsAccount}&project={Project}", machine.Opened[0].AbsoluteUri);
        Assert.Equal($"https://console.cloud.google.com/projectcreate?{AsAccount}", machine.Opened[1].AbsoluteUri);
        Assert.All(connection.Troubles, trouble => Assert.Contains(AsAccount, trouble.Page, StringComparison.Ordinal));
    }

    [Fact]
    public void AConnectionWithoutAProjectAsksForItBeforeTheClient()
    {
        Execute("gmail-add", ("name", "work"), ("email", Address), ("project", string.Empty));

        Assert.Equal("account", Connection("work").Step);
        Assert.Empty(Connection("work").Console);
        Assert.Throws<InstallerException>(() => Execute("gmail-client", ("name", "work"), ("json", ClientJson)));

        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));

        Assert.Equal("client", Connection("work").Step);
    }

    [Fact]
    public void ALoginPreselectsTheAccountOnGooglesChooserReadsTheAddressAndRegistersAWorkingConnection()
    {
        Consents();
        Works();

        Connect("work");

        var connection = Connection("work");
        var consent = HttpUtility.ParseQueryString(machine.Opened.Single(page => page.Host == "accounts.google.com").Query);
        Assert.Equal(Address, consent["login_hint"]);
        Assert.Equal("select_account consent", consent["prompt"]);
        Assert.Equal(GmailConnections.Working, connection.Health);
        Assert.Equal(Address, connection.Address);
        Assert.True(connection.Registered);
        Assert.All(connection.Stages, stage => Assert.Equal("done", stage.State));
        Assert.Equal(Address, store.Load(Account.Parse("work")).Address);
        Assert.Equal(Project, store.Load(Account.Parse("work")).Project);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.PathOf(Account.Parse("work"))));
        Assert.Contains($"claude mcp add --scope user brain-gmail-work -- {Server} serve work", machine.Commands);
        Assert.Contains("brain connector add gmail-work brain-gmail-work", machine.Commands);
        Assert.Equal(temp.Data, machine.Runs.Single(run => run.Args[0] == "connector").Variables["BRAIN_HOME"]);
    }

    [Fact]
    public void TheAccountAndProjectAreKeptInTheChoicesAndTheSecretsAreNot()
    {
        Consents();
        Works();
        Connect("work");
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "threads", """{"threads":[]}""");

        Execute("install");

        var choices = File.ReadAllText(temp.Choices);
        Assert.Equal([new GmailChoice("work", Address, Project)], new ChoicesFile(temp.Choices).Load().Gmail);
        Assert.DoesNotContain("GOCSPX-secret", choices, StringComparison.Ordinal);
        Assert.DoesNotContain("refresh-1", choices, StringComparison.Ordinal);
    }

    [Fact]
    public void AConnectionIsStoredTheMomentItIsGivenSoALeftInstallKeepsIt()
    {
        Execute("gmail-add", ("name", "work"), ("email", Address), ("project", string.Empty));
        var added = new ChoicesFile(temp.Choices).Load().Gmail;

        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));

        Assert.Equal([new GmailChoice("work", Address)], added);
        Assert.Equal([new GmailChoice("work", Address, Project)], new ChoicesFile(temp.Choices).Load().Gmail);
        Assert.Equal(Project, Connection(Reopened(), "work").Project);
    }

    [Fact]
    public void AConnectionWithATokenFileInstallJsonDoesNotNameOpensWithItsAccountProjectAndClient()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address, Project));

        var connection = Connection(Reopened(), "work");

        Assert.Equal(Address, connection.Email);
        Assert.Equal(Project, connection.Project);
        Assert.Equal(ClientId, connection.ClientId);
        Assert.Equal("check", connection.Step);
        Assert.Equal(["done", "done", "done", "next", "todo"], connection.Stages.Select(stage => stage.State));
    }

    [Fact]
    public void ATokenFileWithoutAProjectStillReadsAndOpensOnTheProjectInstallJsonNamesWithoutAWrite()
    {
        var old = $$"""{"client_id":"{{ClientId}}","client_secret":"GOCSPX-secret","refresh_token":"refresh-0","address":"{{Address}}"}""";
        Directory.CreateDirectory(temp.Tokens);
        File.WriteAllText(store.PathOf(Account.Parse("work")), old);
        new ChoicesFile(temp.Choices).Save(new InstallChoices { Data = temp.Data, Gmail = [new GmailChoice("work", Project: Project)] });

        var connection = Connection(Reopened(), "work");

        Assert.Equal(Address, connection.Email);
        Assert.Equal(Project, connection.Project);
        Assert.Equal("check", connection.Step);
        Assert.Equal(old, File.ReadAllText(store.PathOf(Account.Parse("work"))));
    }

    [Fact]
    public void TheClientIdAndSecretPastedWorkAsTheJsonDoes()
    {
        Consents();
        Works();
        Add("work");

        Execute("gmail-client-id", ("name", "work"), ("id", ClientId), ("secret", " GOCSPX-secret "));
        Execute("gmail-login", ("name", "work"));

        var stored = store.Load(Account.Parse("work"));
        Assert.Equal(GmailConnections.Working, Connection("work").Health);
        Assert.Equal(ClientId, stored.ClientId);
        Assert.Equal("GOCSPX-secret", stored.ClientSecret);
    }

    [Theory]
    [InlineData("<your client id>.apps.googleusercontent.com", "GOCSPX-secret", "is not a Google client ID")]
    [InlineData(ClientId, "<your client secret>", "is a placeholder")]
    [InlineData(ClientId, "", "has no client ID or client secret")]
    public void AClientThatIsNotOneGoogleWouldKnowIsRefusedBeforeAnyLogin(string id, string secret, string said)
    {
        Add("work");

        var refused = Assert.Throws<InstallerException>(() => Execute("gmail-client-id", ("name", "work"), ("id", id), ("secret", secret)));

        Assert.Contains(said, refused.Message, StringComparison.Ordinal);
        Assert.Null(Connection("work").ClientId);
        Assert.Empty(machine.Opened);
    }

    [Fact]
    public void AClientOfAnotherProjectIsRefused()
    {
        Add("work");

        var refused = Assert.Throws<InstallerException>(() => Execute("gmail-client", ("name", "work"), ("json", ClientJson.Replace(Project, "brain-home-1234", StringComparison.Ordinal))));

        Assert.StartsWith("this client belongs to the Cloud project brain-home-1234, not example-project-123456", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALoginAsAnotherAccountIsRefusedSaysWhichAndStoresNothing()
    {
        Consents();
        google.Answer(FakeGoogle.Gmail + "profile", """{"emailAddress":"private@gmail.com"}""");

        Connect("work");

        var connection = Connection("work");
        Assert.False(store.Has(Account.Parse("work")));
        Assert.Equal("login", connection.Step);
        Assert.StartsWith("Google logged in private@gmail.com, not me@example.com, so nothing was kept.", connection.Detail, StringComparison.Ordinal);
        Assert.Contains("pick me@example.com on Google's account chooser", connection.Detail, StringComparison.Ordinal);
        Assert.Equal("failed", connection.Stages.Single(stage => stage.Id == "login").State);
        Assert.DoesNotContain(machine.Commands, command => command.StartsWith("claude", StringComparison.Ordinal));
    }

    [Fact]
    public void ATokenThatTurnsOutAnotherAccountsAtTheCheckGoes()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0"));
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "profile", """{"emailAddress":"private@gmail.com"}""");

        Execute("gmail-check", ("name", "work"));

        Assert.Equal("wrong-account", Connection("work").Health);
        Assert.False(store.Has(Account.Parse("work")));
        Assert.Equal(ClientId, Connection("work").ClientId);
    }

    [Theory]
    [InlineData("access_denied", "is not one of its test users", "auth/audience")]
    [InlineData("org_internal", "consent screen of example-project-123456 is Internal", "auth/audience")]
    [InlineData("admin_policy_enforced", "admin of me@example.com", "auth/audience")]
    [InlineData("invalid_client", "Google does not know this client ID: check you copied it from the Clients page of your project", "auth/clients")]
    public void GooglesRefusalOnTheRedirectComesBackWithItsExplanationAndThePageThatFixesIt(string error, string says, string page)
    {
        machine.ConsentError = error;

        Connect("work");
        var connection = Connection("work");
        Execute("gmail-fix", ("name", "work"));

        Assert.StartsWith($"Google refused the login with {error}.", connection.Detail, StringComparison.Ordinal);
        Assert.Contains(says, connection.Detail, StringComparison.Ordinal);
        Assert.Equal($"https://console.cloud.google.com/{page}?{AsAccount}&project={Project}", connection.FixPage);
        Assert.Equal(connection.FixPage, machine.Opened[^1].AbsoluteUri);
        Assert.False(connection.Busy);
        Assert.False(store.Has(Account.Parse("work")));
        Assert.Empty(google.Requests);
    }

    [Fact]
    public void ACancelledLoginFreesTheSectionAndNamesTheLikeliestErrorPage()
    {
        machine.ConsentCode = null;
        Add("work");
        Execute("gmail-client", ("name", "work"), ("json", ClientJson));

        setup.Execute(new InstallerCommand("gmail-login", new Dictionary<string, string> { ["name"] = "work" }), CancellationToken.None);
        WaitUntil(() => Connection("work").Waiting);
        var waiting = Connection("work");
        var refused = Assert.Throws<InstallerException>(() => Execute("build"));
        Assert.Contains("\"Cancel the login\" in the Gmail section", refused.Message, StringComparison.Ordinal);
        var chosen = Assert.Throws<InstallerException>(() => Execute("choose", ("field", "mode"), ("value", "plan")));
        Assert.Contains("\"Cancel the login\" in the Gmail section", chosen.Message, StringComparison.Ordinal);
        Execute("gmail-cancel", ("name", "work"));

        var connection = Connection("work");
        Assert.Equal("busy", waiting.Step);
        Assert.Contains("cancel the login here", waiting.Detail, StringComparison.Ordinal);
        Assert.Equal(["invalid_client", "access_denied", "org_internal", "admin_policy_enforced"], waiting.Troubles.Select(trouble => trouble.Code));
        Assert.False(connection.Busy);
        Assert.False(connection.Waiting);
        Assert.Equal("login", connection.Step);
        Assert.StartsWith("You cancelled the login, and nothing was stored.", connection.Detail, StringComparison.Ordinal);
        Assert.Contains("Error 401 invalid_client: Google does not know this client ID", connection.Detail, StringComparison.Ordinal);
        Assert.Equal($"https://console.cloud.google.com/auth/clients?{AsAccount}&project={Project}", connection.FixPage);
        Assert.Null(setup.View().Problem);
        Assert.Throws<InstallerException>(() => Execute("gmail-cancel", ("name", "work")));
        Execute("build");
        Assert.Contains(machine.Commands, command => command.StartsWith("build.sh", StringComparison.Ordinal) || command.StartsWith("dotnet-guard.sh", StringComparison.Ordinal));
    }

    [Fact]
    public void AConnectionRegisteredTheSameAlreadyIsSkipped()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-1", Address));
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));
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
    public void AGmailApiNotEnabledAtTheLoginStoresNothingAndNamesThePageThatEnablesItAsTheAccount()
    {
        Consents();
        google.Answer(FakeGoogle.Gmail + "profile", Disabled(), HttpStatusCode.Forbidden);

        Connect("work");
        var refused = Connection("work");
        Execute("gmail-fix", ("name", "work"));
        Consents();
        Works();
        Execute("gmail-login", ("name", "work"));

        Assert.Equal("login", refused.Step);
        Assert.StartsWith("The Gmail API is not enabled in example-project-123456", refused.Detail, StringComparison.Ordinal);
        Assert.Equal($"{Activation}&{AsAccount}", refused.FixPage);
        Assert.Equal(refused.FixPage, machine.Opened[^2].AbsoluteUri);
        Assert.False(refused.Registered);
        Assert.Equal(GmailConnections.Working, Connection("work").Health);
        Assert.True(Connection("work").Registered);
    }

    [Fact]
    public void AGmailApiDisabledAfterTheLoginOpensThePageThatEnablesItAsTheAccountAndDoneTriesAgain()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address));
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "threads", Disabled(), HttpStatusCode.Forbidden);

        Execute("gmail-check", ("name", "work"));
        var refused = Connection("work");
        google.Refreshes();
        google.Answer(FakeGoogle.Gmail + "threads", """{"threads":[]}""");
        Execute("gmail-done", ("name", "work"));

        Assert.Equal("api-disabled", refused.Health);
        Assert.Equal("api", refused.Step);
        Assert.Equal($"{Activation}&{AsAccount}", refused.FixPage);
        Assert.Contains(machine.Opened, page => page.AbsoluteUri == refused.FixPage);
        Assert.Equal(GmailConnections.Working, Connection("work").Health);
        Assert.True(Connection("work").Registered);
    }

    [Fact]
    public void AStoredTokenWithNoAccountNamedIsNeitherReadNorRegisteredByTheInstall()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0"));

        Execute("install");

        var connection = Connection("work");
        Assert.Equal("account", connection.Step);
        Assert.False(connection.Registered);
        Assert.Null(store.AddressOf(Account.Parse("work")));
        Assert.Empty(google.Requests);
        Assert.Contains(setup.View().Log, line => line == "skipped    gmail work: it does not work yet, so it is not registered: give its Google account and Cloud project first");
        Assert.DoesNotContain(machine.Commands, command => command.Contains("brain-gmail-work", StringComparison.Ordinal));
        Assert.Empty(new ChoicesFile(temp.Choices).Load().Gmail ?? []);
    }

    [Fact]
    public void MovingAConnectionToAnotherProjectDropsTheOldProjectsClientAndToken()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address));
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));

        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", "brain-home-1234"));

        Assert.False(store.Has(Account.Parse("work")));
        Assert.Null(Connection("work").ClientId);
        Assert.Equal("client", Connection("work").Step);
    }

    [Fact]
    public void AReadOnlyScopeNotGrantedRunsTheConsentAgainOnDone()
    {
        Consents();
        google.Answer(FakeGoogle.Gmail + "profile", $$"""{"emailAddress":"{{Address}}"}""");
        google.Refreshes();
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
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address));
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));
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
    public void ASecondNameForTheSameAddressIsRefusedAndStoresNothing()
    {
        store.Save(Account.Parse("private"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-p", Address));
        Consents();
        google.Answer(FakeGoogle.Gmail + "profile", $$"""{"emailAddress":"{{Address}}"}""");

        Connect("work");

        var connection = Connection("work");
        Assert.Equal("login", connection.Step);
        Assert.Contains("is connected as private already", connection.Detail, StringComparison.Ordinal);
        Assert.False(store.Has(Account.Parse("work")));
        Assert.True(store.Has(Account.Parse("private")));
        Assert.DoesNotContain(machine.Commands, command => command.StartsWith("claude", StringComparison.Ordinal));
    }

    [Fact]
    public void ANameThatIsNotLowercaseHyphenatedOrTakenOrAnAccountThatIsNoAddressIsRefused()
    {
        Add("work");

        Assert.Throws<InstallerException>(() => Execute("gmail-add", ("name", "Work Mail"), ("email", Address), ("project", Project)));
        Assert.Throws<InstallerException>(() => Execute("gmail-add", ("name", "work"), ("email", Address), ("project", Project)));
        Assert.Throws<InstallerException>(() => Execute("gmail-add", ("name", "home"), ("email", "me"), ("project", Project)));
        Assert.Throws<InstallerException>(() => Execute("gmail-add", ("name", "home"), ("email", Address), ("project", "Brain Work")));
        Assert.Throws<InstallerException>(() => Execute("gmail-client", ("name", "work"), ("json", """{"web":{}}""")));
    }

    [Fact]
    public void ALaterConnectionTakesTheClientOfOneLoggedInBeforeInTheSameProjectOnly()
    {
        store.Save(Account.Parse("private"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-p", "p@example.com"));
        Execute("gmail-account", ("name", "private"), ("email", "p@example.com"), ("project", Project));

        Add("work");
        Execute("gmail-add", ("name", "home"), ("email", "h@example.com"), ("project", "brain-home-1234"));

        Assert.Equal(ClientId, Connection("work").ClientId);
        Assert.Equal("login", Connection("work").Step);
        Assert.Null(Connection("home").ClientId);
        Assert.Equal("client", Connection("home").Step);
    }

    [Fact]
    public void AConnectionRegisteredInAnEarlierInstallOpensRegistered()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address, Project));
        Register("work", Server);

        var connection = Connection(Reopened(), "work");

        Assert.True(connection.Registered);
        Assert.Equal(["done", "done", "done", "next", "done"], connection.Stages.Select(stage => stage.State));
        Assert.Empty(machine.Runs);
    }

    [Fact]
    public void AConnectionRegisteredToStartAnotherServerOrNotWithBrainIsNotRegistered()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address, Project));
        Register("work", "/elsewhere/brain-gmail");
        var elsewhere = Connection(Reopened(), "work");
        Register("work", Server);
        File.WriteAllText(Path.Combine(temp.Data, "connectors.tsv"), "scheme\tserver\n");

        Assert.False(elsewhere.Registered);
        Assert.False(Connection(Reopened(), "work").Registered);
        Assert.Equal("todo", Connection("work").Stages.Single(stage => stage.Id == "register").State);
    }

    [Fact]
    public void RemovingAWorkingConnectionAsksFirstThenRemovesAllOfIt()
    {
        Consents();
        Works();
        Connect("work");
        Add("home");
        var registered = Connection("work").Registered;

        var asked = Assert.Throws<InstallerException>(() => Execute("gmail-remove", ("name", "work")));
        Execute("gmail-remove", ("name", "work"), ("sure", "true"));

        Assert.True(registered);
        Assert.Equal("work holds a client, a login or a registration: confirm that you want to remove it", asked.Message);
        Assert.Equal(["home"], setup.View().Gmail.Connections.Select(connection => connection.Name));
        Assert.DoesNotContain(Reopened().View().Gmail.Connections, connection => connection.Name == "work");
        Assert.Equal([new GmailChoice("home", Address, Project)], new ChoicesFile(temp.Choices).Load().Gmail);
        Assert.False(File.Exists(store.PathOf(Account.Parse("work"))));
        Assert.DoesNotContain("brain-gmail-work", File.ReadAllText(machine.ClaudeState!), StringComparison.Ordinal);
        Assert.DoesNotContain("gmail-work", File.ReadAllText(Path.Combine(temp.Data, "connectors.tsv")), StringComparison.Ordinal);
        Assert.Contains("brain connector remove gmail-work", machine.Commands);
        Assert.Contains("claude mcp remove --scope user brain-gmail-work", machine.Commands);
    }

    [Fact]
    public void AMistypedConnectionIsRemovedWithoutAConfirmAndNothingIsUnregistered()
    {
        Add("wrok");
        var asks = Connection("wrok").AsksFirst;

        Execute("gmail-remove", ("name", "wrok"));

        Assert.False(asks);
        Assert.Empty(setup.View().Gmail.Connections);
        Assert.Empty(new ChoicesFile(temp.Choices).Load().Gmail ?? []);
        Assert.Empty(machine.Runs);
        Assert.Throws<InstallerException>(() => Execute("gmail-remove", ("name", "wrok")));
    }

    [Fact]
    public void ARegisteredLoggedInConnectionAsksFirstWhetherItsCheckHasNotRunOrFailed()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address, Project));
        Register("work", Server);
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));
        var opened = Connection("work");

        Assert.Throws<InstallerException>(() => Execute("gmail-remove", ("name", "work")));
        google.Answer(FakeGoogle.Token, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""", HttpStatusCode.BadRequest);
        Execute("gmail-check", ("name", "work"));
        var revoked = Connection("work");
        Assert.Throws<InstallerException>(() => Execute("gmail-remove", ("name", "work")));

        Assert.Equal("unchecked", opened.Health);
        Assert.True(opened.AsksFirst);
        Assert.Equal("token-revoked", revoked.Health);
        Assert.True(revoked.AsksFirst);
        Assert.True(store.Has(Account.Parse("work")));
        Assert.True(Connection("work").Registered);
        Assert.Empty(machine.Runs);
    }

    [Fact]
    public void AClientKeptBeforeAnyLoginAsksFirst()
    {
        Add("work");
        Execute("gmail-client", ("name", "work"), ("json", ClientJson));

        Assert.True(Connection("work").AsksFirst);
        Assert.Throws<InstallerException>(() => Execute("gmail-remove", ("name", "work")));
        Assert.Equal(ClientId, Connection("work").ClientId);
    }

    [Fact]
    public async Task AConnectionBeingCheckedIsRefusedWholeBeforeAnythingIsUnregistered()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address, Project));
        Register("work", Server);
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));
        var held = new TaskCompletionSource();
        google.Hold = held.Task;
        Works();

        var checking = setup.CheckConnections(CancellationToken.None);
        WaitUntil(() => Connection("work").Busy);
        var refused = Assert.Throws<InstallerException>(() => Execute("gmail-remove", ("name", "work"), ("sure", "true")));
        held.SetResult();
        await checking.ConfigureAwait(true);

        Assert.Equal("work is checking already", refused.Message);
        Assert.Empty(machine.Runs);
        Assert.True(store.Has(Account.Parse("work")));
        Assert.True(Connection("work").Registered);
        Assert.Equal(GmailConnections.Working, Connection("work").Health);
        Assert.Equal([new GmailChoice("work", Address, Project)], new ChoicesFile(temp.Choices).Load().Gmail);
    }

    [Fact]
    public void AConnectionThatCannotBeUnregisteredIsKeptWhole()
    {
        Consents();
        Works();
        Connect("work");
        machine.Fails["brain"] = 1;

        Execute("gmail-remove", ("name", "work"), ("sure", "true"));

        Assert.Equal("work could not be unregistered, so it is kept whole; the log says why", setup.View().Problem);
        Assert.False(Connection("work").Busy);
        Assert.True(store.Has(Account.Parse("work")));
        Assert.True(Connection("work").Registered);
        Assert.Equal([new GmailChoice("work", Address, Project)], new ChoicesFile(temp.Choices).Load().Gmail);
    }

    [Fact]
    public void AClientIsKeptTheMomentItIsGivenSoAnInstallLeftBeforeTheLoginOpensPastIt()
    {
        Add("work");

        Execute("gmail-client", ("name", "work"), ("json", ClientJson));

        var connection = Connection(Reopened(), "work");
        var path = store.PathOf(Account.Parse("work"));
        Assert.Equal(ClientId, connection.ClientId);
        Assert.Equal("login", connection.Step);
        Assert.Equal(["done", "done", "next", "todo", "todo"], connection.Stages.Select(stage => stage.State));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Equal(new StoredAccount(ClientId, "GOCSPX-secret", null, null, Project), store.Peek(Account.Parse("work")));
        Assert.DoesNotContain("GOCSPX-secret", File.ReadAllText(temp.Choices), StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherClientGivenToALoggedInConnectionDropsTheLoginItsTokenWasForAndTheSameClientKeepsIt()
    {
        store.Save(Account.Parse("work"), new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address, Project));
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));

        Execute("gmail-client-id", ("name", "work"), ("id", ClientId), ("secret", "GOCSPX-new"));
        var same = store.Peek(Account.Parse("work"));
        Execute("gmail-client-id", ("name", "work"), ("id", "223456789012-def456.apps.googleusercontent.com"), ("secret", "GOCSPX-other"));

        Assert.Equal(new StoredAccount(ClientId, "GOCSPX-new", "refresh-0", Address, Project), same);
        Assert.False(store.Has(Account.Parse("work")));
        Assert.Equal("login", Connection("work").Step);
    }

    /// <summary>
    /// Both directories hold a login named work: a new project and a removal each delete both, name both files in the
    /// log, and leave no login of the old one.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AProjectChangeAndARemovalOfAClashingConnectionNameBothFilesTheyDelete(bool removal)
    {
        var work = Account.Parse("work");
        var former = new AccountStore(temp.FormerTokens, Path.Combine(temp.Root, "none"));
        store.Save(work, new StoredAccount(ClientId, "GOCSPX-secret", "refresh-0", Address, Project));
        former.Save(work, new StoredAccount(ClientId, "GOCSPX-old", "refresh-old", Address, Project));
        Execute("gmail-account", ("name", "work"), ("email", Address), ("project", Project));
        var clashing = setup.View().Gmail.Former.Clashing;

        if (removal)
        {
            Execute("gmail-remove", ("name", "work"), ("sure", "true"));
        }
        else
        {
            Execute("gmail-account", ("name", "work"), ("email", Address), ("project", "another-project-654321"));
        }

        var log = setup.View().Log;
        Assert.Equal(["work"], clashing);
        Assert.Contains($"deleted    {Path.Combine(temp.Tokens, "work.json")}: a client and login of gmail work", log);
        Assert.Contains($"deleted    {former.PathOf(work)}: a client and login of gmail work", log);
        Assert.Empty(store.Names());
        Assert.False(store.Has(work));
    }

    /// <summary>Registers the connection with Claude Code, started as <paramref name="command"/>, and with brain, as an earlier install did.</summary>
    private void Register(string name, string command)
    {
        var registered = $$$$"""{"mcpServers":{"brain-gmail-{{{{name}}}}":{"type":"stdio","command":"{{{{command}}}}","args":["serve","{{{{name}}}}"]}}}""";
        File.WriteAllText(machine.ClaudeState!, registered);
        File.WriteAllText(Path.Combine(temp.Data, "connectors.tsv"), $"scheme\tserver\ngmail-{name}\tbrain-gmail-{name}\n");
    }

    /// <summary>Adds the connection for the account and project.</summary>
    private void Add(string name) => Execute("gmail-add", ("name", name), ("email", Address), ("project", Project));

    /// <summary>Adds the connection, gives it the client and logs it in.</summary>
    private void Connect(string name)
    {
        Add(name);
        Execute("gmail-client", ("name", name), ("json", ClientJson));
        Execute("gmail-login", ("name", name));
    }

    /// <summary>Google grants read-only mail to the next consent.</summary>
    private void Consents() =>
        google.Answer(FakeGoogle.Token, $$"""{"access_token":"a","expires_in":3600,"refresh_token":"refresh-1","scope":"{{GoogleOAuth.Scope}}"}""");

    /// <summary>
    /// The account works: the profile names it, as the login reads it with the token it was given, or the check does,
    /// and the token refreshes and a read goes through.
    /// </summary>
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

    private static void WaitUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "the condition did not hold within ten seconds");
            Thread.Sleep(10);
        }
    }

    private static ConnectionView Connection(Setup opened, string name) => opened.View().Gmail.Connections.Single(connection => connection.Name == name);

    private ConnectionView Connection(string name) => Connection(setup, name);

    /// <summary>The installer opened again on this machine, on what install.json and the token files hold now.</summary>
    private Setup Reopened()
    {
        var gmail = new GmailConnections(store, http, TimeProvider.System, machine, () => { });
        var options = new InstallerOptions(temp.Choices, Publish: false, new InstallChoices { Data = temp.Data });
        return new Setup(temp.At, temp.Root, temp.Checkout, new ChoicesFile(temp.Choices), options, machine, gmail, TimeProvider.System, () => { });
    }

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
