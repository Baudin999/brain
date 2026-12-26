using System.Text.Json.Nodes;
using Brain.Gmail;
using Brain.Gmail.Tests;

namespace BrainInstaller.Tests;

/// <summary>
/// One run of the installer, driven by its commands as the window sends them and read through its one query, into a
/// machine in a temp directory. The build and the registrations only record; Google is a fake.
/// </summary>
public sealed class SetupTests : IDisposable
{
    private readonly TempMachine temp = new();
    private readonly FakeMachine machine = new();
    private readonly FakeGoogle google = new();
    private readonly HttpClient http;

    public SetupTests() => http = new HttpClient(google, disposeHandler: false);

    private string ClaudeMd => Path.Combine(temp.At.ClaudeHome, "CLAUDE.md");

    public void Dispose()
    {
        http.Dispose();
        google.Dispose();
        machine.Dispose();
        temp.Dispose();
    }

    [Fact]
    public void AFirstInstallSuggestsEveryChoiceButAutoAndShowsEachChangeBeforeContinue()
    {
        var setup = NewSetup();

        var view = setup.View();

        Assert.Equal(Setup.Choosing, view.Status);
        Assert.False(view.Settings.Choices.Development);
        Assert.Equal("default", view.Settings.Choices.Mode);
        Assert.True(view.Settings.Choices.Aot);
        Assert.Equal(temp.Data, view.Settings.Choices.Data);
        Assert.Empty(view.Settings.Choices.Asks);
        Assert.Contains(view.Settings.Preview!.Changes, change => change.Target == ClaudeMd);
        Assert.StartsWith("That is every change:", view.Settings.Preview.Continue, StringComparison.Ordinal);
        Assert.Equal(["brain", "gmail"], view.Build.Targets.Select(target => target.Name));
        Assert.Contains(view.About, paragraph => paragraph.Contains("never writes code itself", StringComparison.Ordinal));
        Assert.False(Directory.Exists(temp.At.ClaudeHome));
        Assert.False(File.Exists(temp.Choices));
    }

    [Fact]
    public void TheViewCarriesTheExportLineOnlyForADataRepoOffTheDefault()
    {
        var setup = NewSetup();
        Assert.Null(setup.View().ExportLine);

        var elsewhere = Path.Combine(temp.Root, "my data");
        Execute(setup, "choose", ("field", "data"), ("value", elsewhere));

        Assert.Equal($"export BRAIN_HOME='{elsewhere}'", setup.View().ExportLine);
    }

    [Fact]
    public void AnOwnClaudeMdMustBeReplacedOrKeptBeforeTheInstallRuns()
    {
        Directory.CreateDirectory(temp.At.ClaudeHome);
        File.WriteAllText(ClaudeMd, "# mine\n");
        var setup = NewSetup();

        var asks = setup.View().Settings.Choices.Asks;
        var refused = Assert.Throws<InstallerException>(() => Execute(setup, "install")).Message;
        Execute(setup, "choose", ("field", "keepClaudeMd"), ("value", "true"));
        Execute(setup, "install");

        Assert.Equal(["keepClaudeMd"], asks);
        Assert.Equal("choose to replace or keep your own CLAUDE.md first", refused);
        Assert.Equal(Setup.Installed, setup.View().Status);
        Assert.Equal("# mine\n", File.ReadAllText(ClaudeMd));
        Assert.Contains("kept       " + ClaudeMd + " (yours)", setup.View().Log);
    }

    [Fact]
    public void TheInstallBuildsMakesEveryChangeRestartsTheWindowAndStoresEveryChoice()
    {
        var setup = NewSetup();
        Execute(setup, "choose", ("field", "mode"), ("value", "acceptEdits"));
        Execute(setup, "choose", ("field", "aot"), ("value", "false"));

        Execute(setup, "install");

        var view = setup.View();
        Assert.Null(view.Problem);
        Assert.Equal(Setup.Installed, view.Status);
        Assert.Contains("dotnet-guard.sh publish src/Brain/Brain.csproj -c Release -o cache/publish --use-current-runtime --nologo -tl:off --self-contained false", machine.Commands);
        Assert.Contains("brain ui --restart", machine.Commands);
        Assert.Equal(temp.Data, machine.Runs.Single(run => run.Args.SequenceEqual(["ui", "--restart"])).Variables["BRAIN_HOME"]);
        Assert.True(Directory.Exists(Path.Combine(temp.Data, ".git")));
        Assert.NotNull(new FileInfo(ClaudeMd).LinkTarget);
        Assert.Equal("acceptEdits", JsonNode.Parse(File.ReadAllText(Path.Combine(temp.At.ClaudeHome, "settings.json")))!["permissions"]!["defaultMode"]!.GetValue<string>());
        var stored = new ChoicesFile(temp.Choices).Load();
        Assert.False(stored.Development);
        Assert.Equal(Brain.Installing.InstallPlan.Parts, stored.Parts);
        Assert.Equal("acceptEdits", stored.Mode);
        Assert.Equal(temp.Data, stored.Data);
        Assert.False(stored.Aot);
        Assert.Empty(stored.Gmail!);
        Assert.Empty(view.Settings.Preview!.Changes);
    }

    [Fact]
    public void ASecondInstallOpensOnTheStoredChoicesAndAPresetTakesThePlaceOfOne()
    {
        Directory.CreateDirectory(Path.Combine(temp.Checkout, "harness", "hooks"));
        File.WriteAllText(Path.Combine(temp.Checkout, "harness", "hooks", "gate.sh"), "#!/bin/sh\n");
        new ChoicesFile(temp.Choices).Save(new InstallChoices { Development = true, Parts = ["hooks"], Mode = "plan", Data = temp.Data, Aot = false });

        var view = NewSetup(new InstallChoices { Mode = "acceptEdits" }).View();

        Assert.True(view.Settings.Choices.Development);
        Assert.Equal(["hooks"], view.Settings.Choices.Parts);
        Assert.Equal("acceptEdits", view.Settings.Choices.Mode);
        Assert.False(view.Settings.Choices.Aot);
        Assert.Contains(view.Settings.Preview!.Changes, change => change.Heading.EndsWith("-> " + Path.Combine(temp.Checkout, "harness", "hooks", "gate.sh"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task APublishRunsOnTheStoredChoicesWithoutAsking()
    {
        new ChoicesFile(temp.Choices).Save(new InstallChoices { Development = false, Mode = "plan", Data = temp.Data, Aot = true });
        var setup = NewSetup(publish: true);

        setup.Publish(CancellationToken.None);
        await setup.Running.ConfigureAwait(true);

        Assert.Equal(Setup.Installed, setup.View().Status);
        Assert.Contains(machine.Commands, command => command.Contains("-p:PublishAot=true", StringComparison.Ordinal));
        var settings = await File.ReadAllTextAsync(Path.Combine(temp.At.ClaudeHome, "settings.json")).ConfigureAwait(true);
        Assert.Equal("plan", JsonNode.Parse(settings)!["permissions"]!["defaultMode"]!.GetValue<string>());
    }

    [Fact]
    public async Task APublishWithAChoiceStillOpenRunsNothing()
    {
        Directory.CreateDirectory(temp.At.ClaudeHome);
        await File.WriteAllTextAsync(ClaudeMd, "# mine\n").ConfigureAwait(true);
        new ChoicesFile(temp.Choices).Save(new InstallChoices { Data = temp.Data });
        var setup = NewSetup(publish: true);

        setup.Publish(CancellationToken.None);
        await setup.Running.ConfigureAwait(true);

        Assert.Equal(Setup.Choosing, setup.View().Status);
        Assert.Empty(machine.Runs);
        Assert.Contains(setup.View().Log, line => line == "publish: choose to replace or keep your own CLAUDE.md first; nothing runs until you press continue");
    }

    [Fact]
    public void ACommandItDoesNotKnowAndAChoiceOutOfRangeAreRefused()
    {
        var setup = NewSetup();

        Assert.Throws<InstallerException>(() => Execute(setup, "format"));
        Assert.Throws<InstallerException>(() => Execute(setup, "choose", ("field", "mode"), ("value", "yolo")));
        Assert.Throws<InstallerException>(() => Execute(setup, "choose", ("field", "data"), ("value", "relative/path")));
        Assert.Throws<InstallerException>(() => Execute(setup, "choose", ("field", "parts"), ("value", "settings")));
    }

    [Fact]
    public void AFailedBuildStopsTheInstallBeforeAnythingChanges()
    {
        machine.Fails["dotnet-guard.sh"] = 1;
        var setup = NewSetup();

        Execute(setup, "install");

        Assert.Equal(Setup.Failed, setup.View().Status);
        Assert.Equal("the build failed; its last lines say why", setup.View().Problem);
        Assert.False(Directory.Exists(temp.At.ClaudeHome));
        Assert.False(File.Exists(temp.Choices));
    }

    [Fact]
    public void AChoiceIsStoredTheMomentItIsMadeAndAFailedInstallKeepsIt()
    {
        machine.Fails["dotnet-guard.sh"] = 1;
        var setup = NewSetup();
        Execute(setup, "choose", ("field", "mode"), ("value", "plan"));
        var made = new ChoicesFile(temp.Choices).Load();

        Execute(setup, "install");

        Assert.Equal("plan", made.Mode);
        Assert.Equal(Setup.Failed, setup.View().Status);
        Assert.Equal("plan", new ChoicesFile(temp.Choices).Load().Mode);
        Assert.Equal("plan", NewSetup().View().Settings.Choices.Mode);
    }

    [Fact]
    public void AChoiceWhileTheInstallRunsIsRefusedAndTheInstallRunsOnTheChoicesItWasGiven()
    {
        var setup = NewSetup();
        string? refused = null;
        machine.WhileBuilding = () =>
        {
            refused ??= Assert.Throws<InstallerException>(() => setup.Execute(Command("choose", ("field", "mode"), ("value", "plan")), CancellationToken.None)).Message;
        };

        Execute(setup, "install");

        Assert.Equal("the installer is busy; choose once it is done", refused);
        Assert.Equal(Setup.Installed, setup.View().Status);
        Assert.Equal("default", setup.View().Settings.Choices.Mode);
    }

    [Fact]
    public void AnInstallMovesTheFormerGmailAccountsAndShowsTheOneItLeavesBeforeAndAfter()
    {
        var client = new StoredAccount("id", "secret", null, null, "example-project-123456");
        var former = new AccountStore(temp.FormerTokens, Path.Combine(temp.Root, "none"));
        former.Save(Account.Parse("private"), client);
        former.Save(Account.Parse("work"), client);
        new AccountStore(temp.Tokens, temp.FormerTokens + "-none").Save(Account.Parse("work"), client with { ClientId = "newer" });
        var setup = NewSetup();

        var before = setup.View().Gmail;
        Assert.True(File.Exists(former.PathOf(Account.Parse("private"))));
        Execute(setup, "install");
        var after = setup.View();

        Assert.Equal(["private", "work"], before.Connections.Select(connection => connection.Name));
        Assert.Equal(["private"], before.Former.Moving);
        Assert.Equal(["work"], before.Former.Clashing);
        Assert.Equal(Setup.Installed, after.Status);
        Assert.Empty(after.Gmail.Former.Moving);
        Assert.Equal(["work"], after.Gmail.Former.Clashing);
        Assert.Equal(["private.json", "work.json"], Directory.GetFiles(temp.Tokens).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("newer", after.Gmail.Connections.Single(connection => connection.Name == "work").ClientId);
        Assert.Contains(after.Log, line => line.StartsWith("moved      gmail private: ", StringComparison.Ordinal));
        Assert.Contains(after.Log, line => line.StartsWith("kept       gmail work in ", StringComparison.Ordinal));
    }

    [Fact]
    public void ChangesThatMovedSinceContinueAreNotMadeAndShowAgain()
    {
        var setup = NewSetup();
        machine.WhileBuilding = () =>
        {
            Directory.CreateDirectory(temp.At.ClaudeHome);
            File.WriteAllText(ClaudeMd, "# mine, made during the build\n");
        };

        Execute(setup, "install");

        var view = setup.View();
        Assert.Equal(Setup.Failed, view.Status);
        Assert.StartsWith("the changes moved since you pressed continue", view.Problem, StringComparison.Ordinal);
        Assert.Equal("# mine, made during the build\n", File.ReadAllText(ClaudeMd));
        Assert.Equal(["keepClaudeMd"], view.Settings.Choices.Asks);
        Assert.Equal(ClaudeMd, Assert.Single(view.Settings.Own).Target);
        Assert.False(File.Exists(temp.Choices));
    }

    [Fact]
    public void AGmailStepWithoutItsNameIsRefusedAtOnce() =>
        Assert.Throws<InstallerException>(() => NewSetup().Execute(Command("gmail-login"), CancellationToken.None));

    private static InstallerCommand Command(string name, params (string Name, string Value)[] args) =>
        new(name, args.ToDictionary(arg => arg.Name, arg => arg.Value));

    private Setup NewSetup(InstallChoices? presets = null, bool publish = false)
    {
        var store = new AccountStore(temp.Tokens, temp.FormerTokens);
        var gmail = new GmailConnections(store, http, TimeProvider.System, machine, () => { });
        var options = new InstallerOptions(temp.Choices, publish, (presets ?? new InstallChoices()) with { Data = temp.Data });
        return new Setup(temp.At, temp.Root, temp.Checkout, new ChoicesFile(temp.Choices), options, machine, gmail, TimeProvider.System, () => { });
    }

    /// <summary>Runs a command as the window sends it, and waits for the work it started.</summary>
    private static void Execute(Setup setup, string name, params (string Name, string Value)[] args)
    {
        setup.Execute(new InstallerCommand(name, args.ToDictionary(arg => arg.Name, arg => arg.Value)), CancellationToken.None);
        setup.Running.GetAwaiter().GetResult();
    }
}
