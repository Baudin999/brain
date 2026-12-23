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
        temp.Store.Save(TempAccounts.Work, new StoredAccount("id", "secret", "refresh"));
        File.WriteAllText(temp.Store.PathOf(TempAccounts.Work), """{"client_id":"id","client_secret":"secret","refresh_token":"refresh","address":"me@example.com"}""");

        Assert.Equal(new StoredAccount("id", "secret", "refresh", "me@example.com"), temp.Store.Load(TempAccounts.Work));
    }

    [Fact]
    public void AnAccountWithoutALoginSaysHowToLogIn()
    {
        using var temp = new TempAccounts();

        var failed = Assert.Throws<GmailException>(() => temp.Store.Load(TempAccounts.Private));

        Assert.Equal("account private has no token: run brain-gmail login private <client.json>", failed.Message);
    }

    [Theory]
    [InlineData("../work")]
    [InlineData("Work")]
    [InlineData("")]
    [InlineData("work/x")]
    public void AnAccountThatIsNotLowercaseHyphenatedIsRefused(string account)
    {
        var failed = Assert.Throws<GmailException>(() => Account.Parse(account));

        Assert.Equal($"account \"{account}\" is not lowercase-hyphenated, such as work or private-mail", failed.Message);
    }

    [Fact]
    public void AnAccountsServerIsNamedForIt()
    {
        Assert.Equal("brain-gmail-work", TempAccounts.Work.Server);
    }
}
