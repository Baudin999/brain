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
        var exit = await Cli.Run(["send", "work"], temp.Store, Stream.Null, err, CancellationToken.None);

        Assert.Equal(2, exit);
        Assert.StartsWith("usage:", err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALoginNamesAWrongAccountBeforeItReadsTheClient()
    {
        var exit = await Cli.Run(["login", "Work", "missing.json"], temp.Store, Stream.Null, err, CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Equal("brain-gmail: account \"Work\" is not lowercase-hyphenated, such as work or private-mail\n", err.ToString());
    }

    [Theory]
    [InlineData("""{"web":{"client_id":"id","client_secret":"secret"}}""", "is not a Desktop app OAuth client")]
    [InlineData("not json", "is not a Desktop app OAuth client")]
    [InlineData("""{"installed":{"client_id":"id"}}""", "has no client ID or client secret")]
    [InlineData("""{"installed":{"client_id":"<your client id>.apps.googleusercontent.com","client_secret":"GOCSPX-a"}}""", "is not a Google client ID")]
    [InlineData("""{"installed":{"client_id":"123456789012-abc.apps.googleusercontent.com","client_secret":"<your client secret>"}}""", "a placeholder")]
    public async Task ALoginRefusesAClientThatIsNotADesktopAppOrHoldsPlaceholders(string json, string said)
    {
        var client = Path.Combine(temp.Root, "client.json");
        await File.WriteAllTextAsync(client, json);

        var exit = await Cli.Run(["login", "work", client], temp.Store, Stream.Null, err, CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Contains(said, err.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Store.Directory));
    }

    [Fact]
    public void ADesktopAppClientIsRead()
    {
        var client = Path.Combine(temp.Root, "client.json");
        File.WriteAllText(client, """{"installed":{"client_id":"123456789012-abc.apps.googleusercontent.com","project_id":"example-project-123456","client_secret":"GOCSPX-secret","redirect_uris":["http://localhost"]}}""");

        Assert.Equal(new OAuthClient("123456789012-abc.apps.googleusercontent.com", "GOCSPX-secret", "example-project-123456"), OAuthClient.Read(client));
    }
}
