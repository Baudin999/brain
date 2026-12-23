namespace BrainInstaller.Tests;

/// <summary>The installer's command line and the file its choices are kept in.</summary>
public sealed class OptionsTests : IDisposable
{
    private readonly TempMachine temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void EachFlagPresetsOneChoice()
    {
        var options = InstallerOptions.Parse(
        [
            "--settings", Path.Combine(temp.Root, "other.json"), "--publish", "--development", "--harness-parts", "CLAUDE.md,hooks",
            "--permission-mode", "plan", "--data", temp.Data, "--keep-claude-md", "--replace-settings", "--jit", "--gmail", "work:me@example.com:example-project-123456,private",
        ], temp.Home);

        Assert.Equal(Path.Combine(temp.Root, "other.json"), options.Settings);
        Assert.True(options.Publish);
        var presets = options.Presets;
        Assert.True(presets.Development);
        Assert.Equal(["CLAUDE.md", "hooks"], presets.Parts);
        Assert.Equal("plan", presets.Mode);
        Assert.Equal(temp.Data, presets.Data);
        Assert.True(presets.KeepClaudeMd);
        Assert.False(presets.KeepSettings);
        Assert.False(presets.Aot);
        Assert.Equal([new GmailChoice("work", "me@example.com", "example-project-123456"), new GmailChoice("private")], presets.Gmail);
    }

    [Theory]
    [InlineData("--yes")]
    [InlineData("--permission-mode", "yolo")]
    [InlineData("--harness-parts", "settings")]
    [InlineData("--gmail", "Work")]
    [InlineData("--gmail", "work:not-an-address")]
    [InlineData("--gmail", "work:me@example.com:Brain Work")]
    [InlineData("--data")]
    [InlineData("--data", "relative/brain")]
    public void AFlagItDoesNotKnowOrAValueOutOfRangeIsRefused(params string[] args) =>
        Assert.Throws<InstallerException>(() => InstallerOptions.Parse(args, temp.Home));

    [Fact]
    public void NoneLinksNoPart() => Assert.Empty(InstallerOptions.Parse(["--harness-parts", "none"], temp.Home).Presets.Parts!);

    [Fact]
    public void AFlagAndTheWindowMakeAChoiceAlike()
    {
        var flagged = InstallerOptions.Parse(["--data", "~/brain"], temp.Home).Presets;
        var chosen = Choice.Make(new InstallChoices(), Choice.Data, "~/brain", temp.Home);

        Assert.Equal(Path.Combine(temp.Home, "brain"), flagged.Data);
        Assert.Equal(flagged, chosen);
    }

    [Fact]
    public void TheChoicesRoundTripAndAPresetTakesThePlaceOfOne()
    {
        var file = new ChoicesFile(temp.Choices);
        var stored = new InstallChoices { Development = false, Mode = "plan", Data = temp.Data, KeepSettings = true, Aot = true, Gmail = [new GmailChoice("work", "me@example.com", "example-project-123456")] };

        file.Save(stored);
        var loaded = file.Load().With(new InstallChoices { Mode = "acceptEdits" });

        Assert.True(file.Exists);
        Assert.Equal("acceptEdits", loaded.Mode);
        Assert.Equal(temp.Data, loaded.Data);
        Assert.True(loaded.KeepSettings);
        Assert.Null(loaded.KeepClaudeMd);
        Assert.Equal([new GmailChoice("work", "me@example.com", "example-project-123456")], loaded.Gmail);
        Assert.DoesNotContain("keepClaudeMd", File.ReadAllText(temp.Choices), StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnreadableChoicesFileIsRefusedByName()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(temp.Choices)!);
        File.WriteAllText(temp.Choices, "not json");

        var refused = Assert.Throws<InstallerException>(() => new ChoicesFile(temp.Choices).Load());

        Assert.StartsWith(temp.Choices + " is not the installer's choices", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCheckoutIsTheNearestFolderWithTheHarnessAndTheLauncher()
    {
        var deep = Path.Combine(temp.Checkout, "src", "installer", "bin", "Release", "net10.0");
        Directory.CreateDirectory(deep);

        Assert.Equal(temp.Checkout, Places.Checkout(deep));
        Assert.Throws<InstallerException>(() => Places.Checkout(temp.Root));
    }
}
