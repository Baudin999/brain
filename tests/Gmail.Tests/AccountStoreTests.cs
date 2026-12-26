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
}
