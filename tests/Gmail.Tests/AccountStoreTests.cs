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

        temp.Store.Save("work", new StoredAccount("id", "secret", "refresh"));

        Assert.Equal(new StoredAccount("id", "secret", "refresh"), temp.Store.Load("work"));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(temp.Store.PathOf("work")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(temp.Store.Directory));
        Assert.Single(Directory.GetFiles(temp.Store.Directory));
    }

    [Fact]
    public void AnAccountWithoutALoginSaysHowToLogIn()
    {
        using var temp = new TempAccounts();

        var failed = Assert.Throws<GmailException>(() => temp.Store.Load("private"));

        Assert.Equal("account private has no token: run brain-gmail login private <client.json>", failed.Message);
    }

    [Theory]
    [InlineData("../work")]
    [InlineData("Work")]
    [InlineData("")]
    [InlineData("work/x")]
    public void AnAccountThatIsNotLowercaseHyphenatedIsRefused(string account)
    {
        using var temp = new TempAccounts();

        Assert.Throws<GmailException>(() => temp.Store.PathOf(account));
    }
}
