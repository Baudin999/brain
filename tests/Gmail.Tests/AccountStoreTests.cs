using Brain.PluginKit;

namespace Brain.Gmail.Tests;

public sealed class AccountStoreTests
{
    [Fact]
    public void ASavedLoginReadsBackAndOnlyTheUserCanReadIt()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempAccounts();

        temp.Store.Save(TempAccounts.Work, new StoredAccount("id", "secret", "refresh"));

        Assert.Equal(new StoredAccount("id", "secret", "refresh"), temp.Store.Load(TempAccounts.Work));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(temp.Store.PathOf(TempAccounts.Work)));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(temp.Store.Directory));
        Assert.Single(Directory.GetFiles(temp.Store.Directory));
    }

    [Fact]
    public void ATokenFileFromBeforeTheProjectWasKeptReadsWithNone()
    {
        using var temp = new TempAccounts();
        Directory.CreateDirectory(temp.Store.Directory);
        File.WriteAllText(temp.Store.PathOf(TempAccounts.Work), """{"client_id":"id","client_secret":"secret","refresh_token":"refresh","address":"me@example.com"}""");

        Assert.Equal(new StoredAccount("id", "secret", "refresh", "me@example.com"), temp.Store.Load(TempAccounts.Work));
    }

    [Fact]
    public void AClientKeptBeforeItsLoginIsNoLoginAndALogoutKeepsTheClient()
    {
        using var temp = new TempAccounts();
        temp.Store.Save(TempAccounts.Work, new StoredAccount("id", "secret", null, Project: "example-project-123456"));

        var kept = File.ReadAllText(temp.Store.PathOf(TempAccounts.Work));
        var unread = Assert.Throws<PluginException>(() => temp.Store.Load(TempAccounts.Work));
        temp.Store.Save(TempAccounts.Private, new StoredAccount("id", "secret", "refresh", "me@example.com", "example-project-123456"));
        temp.Store.Logout(TempAccounts.Private);

        Assert.False(temp.Store.Has(TempAccounts.Work));
        Assert.Equal(["private", "work"], temp.Store.Names());
        Assert.DoesNotContain("refresh_token", kept, StringComparison.Ordinal);
        Assert.Contains("holds no refresh token", unread.Message, StringComparison.Ordinal);
        Assert.False(temp.Store.Has(TempAccounts.Private));
        Assert.Equal(new StoredAccount("id", "secret", null, null, "example-project-123456"), temp.Store.Peek(TempAccounts.Private));
    }

    [Fact]
    public void AnAccountWithoutALoginSaysHowToLogIn()
    {
        using var temp = new TempAccounts();

        var failed = Assert.Throws<PluginException>(() => temp.Store.Load(TempAccounts.Private));

        Assert.Equal("account private has no token: run brain-gmail login private <client.json>", failed.Message);
    }

    [Theory]
    [InlineData("../work")]
    [InlineData("Work")]
    [InlineData("")]
    [InlineData("work/x")]
    public void AnAccountThatIsNotLowercaseHyphenatedIsRefused(string account)
    {
        var failed = Assert.Throws<PluginException>(() => Account.Parse(account));

        Assert.Equal($"account \"{account}\" is not lowercase-hyphenated, such as work or private-mail", failed.Message);
    }

    [Fact]
    public void AnAccountsServerIsNamedForIt()
    {
        Assert.Equal("brain-gmail-work", TempAccounts.Work.Server);
    }

    [Fact]
    public void AnAccountInTheFormerDirectoryWorksThereUntilTheMoveBringsItOverWhole()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempAccounts();
        var stored = new StoredAccount("id", "secret", "refresh", "me@example.com", "example-project-123456");
        var brain = Path.GetDirectoryName(temp.Store.Directory)!;
        Directory.CreateDirectory(brain, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead);
        File.WriteAllText(Path.Combine(brain, "install.json"), "{}");
        var mode = File.GetUnixFileMode(brain);
        Former(temp).Save(TempAccounts.Work, stored with { Address = null });

        temp.Store.Save(TempAccounts.Work, temp.Store.Load(TempAccounts.Work) with { Address = stored.Address });
        Assert.Equal(["work"], temp.Store.Names());
        Assert.False(Directory.Exists(temp.Store.Directory));
        var moved = temp.Store.Move();

        Assert.Equal(["work"], moved.Moving);
        Assert.Equal(stored, temp.Store.Load(TempAccounts.Work));
        Assert.Equal(Path.Combine(temp.Store.Directory, "work.json"), temp.Store.PathOf(TempAccounts.Work));
        Assert.False(Directory.Exists(temp.Former));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(temp.Store.PathOf(TempAccounts.Work)));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(temp.Store.Directory));
        Assert.Equal(mode, File.GetUnixFileMode(brain));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(brain, "install.json")));
        Assert.Empty(temp.Store.Move().Said(temp.Store.Directory));
    }

    [Fact]
    public void AMoveKeepsTheAccountOfTheNewDirectoryAndTellsOfEachFileItLeaves()
    {
        using var temp = new TempAccounts();
        var former = Former(temp);
        temp.With(TempAccounts.Work);
        former.Save(TempAccounts.Work, new StoredAccount("id", "secret", "refresh-old"));
        former.Save(TempAccounts.Private, new StoredAccount("id", "secret", "refresh-p"));
        var stray = Path.Combine(temp.Former, "work.json.12.tmp");
        File.WriteAllText(stray, "{}");

        var said = temp.Store.Move().Said(temp.Store.Directory);

        Assert.Equal("refresh-1", temp.Store.Load(TempAccounts.Work).RefreshToken);
        Assert.Equal("refresh-p", temp.Store.Load(TempAccounts.Private).RefreshToken);
        Assert.Equal("refresh-old", former.Load(TempAccounts.Work).RefreshToken);
        Assert.Equal([stray, former.PathOf(TempAccounts.Work)], Directory.GetFiles(temp.Former).OrderDescending(StringComparer.Ordinal));
        Assert.Contains(said, line => line.StartsWith($"moved      gmail private: its client and login, from {temp.Former}", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith($"kept       gmail work in {temp.Former}", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith($"kept       {stray}", StringComparison.Ordinal));
    }

    [Fact]
    public void AMoveInterruptedBetweenTheCopyAndTheRemovalFinishesTheNextTime()
    {
        using var temp = new TempAccounts();
        temp.With(TempAccounts.Work);
        Directory.CreateDirectory(temp.Former);
        File.Copy(temp.Store.PathOf(TempAccounts.Work), Path.Combine(temp.Former, "work.json"));

        var moved = temp.Store.Move();

        Assert.Empty(moved.Clashing);
        Assert.False(Directory.Exists(temp.Former));
        Assert.Equal("refresh-1", temp.Store.Load(TempAccounts.Work).RefreshToken);
    }

    [Fact]
    public void AMoveThatCannotWriteTheNewDirectoryLosesNothing()
    {
        using var temp = new TempAccounts();
        Former(temp).Save(TempAccounts.Work, new StoredAccount("id", "secret", "refresh"));
        File.WriteAllText(Path.Combine(temp.Root, "brain"), "a file where the directory goes");

        Assert.ThrowsAny<IOException>(temp.Store.Move);

        Assert.Equal("refresh", temp.Store.Load(TempAccounts.Work).RefreshToken);
    }

    [Fact]
    public void RemovingAnAccountRemovesTheOneInTheFormerDirectoryToo()
    {
        using var temp = new TempAccounts();
        temp.With(TempAccounts.Work);
        Former(temp).Save(TempAccounts.Work, new StoredAccount("id", "secret", "refresh-old"));

        var deleted = temp.Store.Remove(TempAccounts.Work);

        Assert.Equal([Path.Combine(temp.Store.Directory, "work.json"), Path.Combine(temp.Former, "work.json")], deleted);
        Assert.Empty(temp.Store.Names());
        Assert.False(Directory.Exists(temp.Former));
    }

    /// <summary>
    /// The two directories share the account: <paramref name="link"/>, under the config directory, is a symlink to
    /// <paramref name="target"/>, a directory or the one file.
    /// </summary>
    [Theory]
    [InlineData("brain-gmail", "brain/gmail")]
    [InlineData("brain/gmail", "../brain-gmail")]
    [InlineData("brain-gmail/work.json", "../brain/gmail/work.json")]
    [InlineData("brain/gmail/work.json", "../../brain-gmail/work.json")]
    public void AnAccountBothDirectoriesShareThroughASymlinkIsNeverMovedAndIsRemovedWhole(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempAccounts();
        var at = Path.Combine(temp.Root, link);
        var real = Path.GetFullPath(target, Path.GetDirectoryName(at)!);
        var holder = real;
        if (Path.HasExtension(real))
        {
            holder = Path.GetDirectoryName(real)!;
        }

        new AccountStore(holder, Path.Combine(temp.Root, "none")).Save(TempAccounts.Work, new StoredAccount("id", "secret", "refresh"));
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        File.CreateSymbolicLink(at, target);

        var said = temp.Store.Move().Said(temp.Store.Directory);

        Assert.Empty(said);
        Assert.Equal(["work"], temp.Store.Names());
        Assert.Equal("refresh", temp.Store.Load(TempAccounts.Work).RefreshToken);
        Assert.NotNull(new FileInfo(at).LinkTarget);

        temp.Store.Remove(TempAccounts.Work);

        Assert.Empty(temp.Store.Names());
        Assert.False(File.Exists(Path.Combine(holder, "work.json")));
    }

    [Fact]
    public void TheUsersAccountsLiveUnderBrainsOwnConfigDirectory() =>
        Assert.EndsWith(Path.Combine("brain", "gmail"), AccountStore.ForUser().Directory, StringComparison.Ordinal);

    /// <summary>The store as brain-gmail kept it before, in the former directory.</summary>
    private static AccountStore Former(TempAccounts temp) => new(temp.Former, Path.Combine(temp.Root, "none"));
}
