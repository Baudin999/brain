namespace Brain.Gmail.Tests;

public sealed class CliTests : IDisposable
{
    private readonly TempAccounts temp = new();
    private readonly StringWriter err = new();

    public void Dispose()
    {
        err.Dispose();
        temp.Dispose();
    }

    [Fact]
    public async Task AWrongCommandLineShowsTheUsage()
    {
        var exit = await Cli.Run(["send", "work"], temp.Store, err, CancellationToken.None);

        Assert.Equal(2, exit);
        Assert.StartsWith("usage:", err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALoginNamesAWrongAccountBeforeItReadsTheClient()
    {
        var exit = await Cli.Run(["login", "Work", "missing.json"], temp.Store, err, CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Equal("brain-gmail: account \"Work\" is not lowercase-hyphenated, such as work or private-mail\n", err.ToString());
    }

    [Theory]
    [InlineData("""{"web":{"client_id":"id","client_secret":"secret"}}""", "is not a Desktop app OAuth client")]
    [InlineData("not json", "is not a Desktop app OAuth client")]
    [InlineData("""{"installed":{"client_id":"id"}}""", "has no client_id or client_secret")]
    public async Task ALoginRefusesAClientThatIsNotADesktopApp(string json, string said)
    {
        var client = Path.Combine(temp.Root, "client.json");
        await File.WriteAllTextAsync(client, json);

        var exit = await Cli.Run(["login", "work", client], temp.Store, err, CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Contains(said, err.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Store.Directory));
    }

    [Fact]
    public void ADesktopAppClientIsRead()
    {
        var client = Path.Combine(temp.Root, "client.json");
        File.WriteAllText(client, """{"installed":{"client_id":"id","client_secret":"secret","redirect_uris":["http://localhost"]}}""");

        Assert.Equal(new OAuthClient("id", "secret"), OAuthClient.Read(client));
    }
}
