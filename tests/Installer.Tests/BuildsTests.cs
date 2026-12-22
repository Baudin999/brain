namespace BrainInstaller.Tests;

/// <summary>The build of brain and every plugin, against a checkout in a temp directory and a machine that only records.</summary>
public sealed class BuildsTests : IDisposable
{
    private readonly TempMachine temp = new();
    private readonly FakeMachine machine = new();

    public void Dispose()
    {
        machine.Dispose();
        temp.Dispose();
    }

    [Fact]
    public void BrainAndEveryPluginWithAProjectAreBuilt()
    {
        var targets = Builds.Targets(temp.Checkout);

        Assert.Equal(["brain", "gmail"], targets.Select(target => target.Name));
        Assert.Equal(Path.Combine("cache", "plugins", "gmail"), targets[1].Output);
        Assert.Equal(Path.Combine("src", "plugins", "gmail", "Gmail.csproj"), targets[1].Project);
    }

    [Fact]
    public async Task AnAotBuildPublishesSelfContainedThroughTheGuardAndStampsBrain()
    {
        var builds = new Builds(temp.Checkout, machine, TimeProvider.System, () => { });

        var built = await builds.Run(aot: true, CancellationToken.None).ConfigureAwait(true);

        Assert.True(built);
        Assert.True(builds.AllBuilt());
        Assert.Equal(
            [
                "build.sh --stamp",
                "dotnet-guard.sh publish src/Brain/Brain.csproj -c Release -o cache/publish --use-current-runtime --nologo -tl:off --self-contained true -p:PublishAot=true",
                "dotnet-guard.sh publish src/plugins/gmail/Gmail.csproj -c Release -o cache/plugins/gmail --use-current-runtime --nologo -tl:off --self-contained true -p:PublishAot=true",
            ],
            machine.Commands);
        Assert.Equal("stamp-1 aot\n", await File.ReadAllTextAsync(Path.Combine(temp.Checkout, "cache", "publish", Builds.StampFile)).ConfigureAwait(true));
        Assert.False(File.Exists(Path.Combine(temp.Checkout, "cache", "plugins", "gmail", Builds.StampFile)));
        Assert.All(builds.View(aot: true).Targets, target => Assert.Equal(Builds.Built, target.Status));
    }

    [Fact]
    public async Task ABuildOfTheOtherKindEmptiesTheFolderFirstAndOfItsOwnKindKeepsIt()
    {
        var builds = new Builds(temp.Checkout, machine, TimeProvider.System, () => { });
        await builds.Run(aot: true, CancellationToken.None).ConfigureAwait(true);
        var left = Path.Combine(temp.Checkout, "cache", "publish", "left-by-aot");
        await File.WriteAllTextAsync(left, string.Empty).ConfigureAwait(true);

        await builds.Run(aot: true, CancellationToken.None).ConfigureAwait(true);
        var keptByAot = File.Exists(left);
        await builds.Run(aot: false, CancellationToken.None).ConfigureAwait(true);

        Assert.True(keptByAot);
        Assert.False(File.Exists(left));
        Assert.Equal("stamp-1\n", await File.ReadAllTextAsync(Path.Combine(temp.Checkout, "cache", "publish", Builds.StampFile)).ConfigureAwait(true));
        Assert.Contains("--self-contained false", machine.Commands.Last(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedBuildStopsTheRestAndSaysWhy()
    {
        machine.Fails["dotnet-guard.sh"] = 1;
        var builds = new Builds(temp.Checkout, machine, TimeProvider.System, () => { });

        var built = await builds.Run(aot: false, CancellationToken.None).ConfigureAwait(true);

        var view = builds.View(aot: false);
        Assert.False(built);
        Assert.Equal([Builds.Failed, Builds.Waiting], view.Targets.Select(target => target.Status));
        Assert.Contains("the build of brain failed with exit code 1", view.Targets[0].Tail);
        Assert.False(File.Exists(Path.Combine(temp.Checkout, "cache", "publish", Builds.StampFile)));
    }
}
