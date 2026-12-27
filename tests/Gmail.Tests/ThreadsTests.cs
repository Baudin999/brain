using System.Net;
using System.Text;
using Brain.PluginKit;

namespace Brain.Gmail.Tests;

public sealed class ThreadsTests : IDisposable
{
    private readonly TempAccounts temp = new();
    private readonly FakeGoogle google = new();
    private readonly HttpClient http;
    private readonly AccessTokens tokens;
    private readonly GmailApi gmail;

    public ThreadsTests()
    {
        google.Refreshes();
        http = new HttpClient(google, disposeHandler: false);
        var clock = new FixedClock();
        tokens = new AccessTokens(TempAccounts.Work, temp.With(TempAccounts.Work), new GoogleOAuth(http, clock), clock);
        gmail = new GmailApi(http, tokens);
    }

    public void Dispose()
    {
        tokens.Dispose();
        http.Dispose();
        google.Dispose();
        temp.Dispose();
    }

    [Fact]
    public async Task TheNewestThreadsArePrintedWholeAsJson()
    {
        var payload = $$$"""{"mimeType":"text/plain","filename":"","headers":{{{Mail.Headers("Anna <anna@example.com>", "Invoice 114", "Tue, 15 Dec 2026 10:00:00 +0100")}}},"body":{"data":"{{{Mail.Body("Pay by Friday.")}}}"}}""";
        google
            .Answer(FakeGoogle.Gmail + "threads?maxResults=2", """{"threads":[{"id":"t2","snippet":"x"},{"id":"t1","snippet":"y"}]}""")
            .Answer(FakeGoogle.Gmail + "threads/t2?format=full", $$"""{"id":"t2","messages":[{"id":"m3","payload":{{payload}}}]}""")
            .Answer(FakeGoogle.Gmail + "threads/t1?format=full", """{"id":"t1","messages":[]}""");
        using var output = new MemoryStream();

        await ThreadsJson.Write(output, await gmail.Newest(2, CancellationToken.None), CancellationToken.None);

        Assert.Equal(
            """[{"id":"t2","messages":[{"id":"m3","from":"Anna \u003Canna@example.com\u003E","to":"me@example.com","date":"Tue, 15 Dec 2026 10:00:00 \u002B0100","subject":"Invoice 114","body":"Pay by Friday."}]},{"id":"t1","messages":[]}]""",
            Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public async Task ASearchPrintsEachMatchingThreadByItsLatestMessageAsJson()
    {
        google
            .Answer(FakeGoogle.Gmail + "threads?q=ACME&maxResults=3", """{"threads":[{"id":"t1","snippet":"Kick&#39;s off Monday"}]}""")
            .Answer(FakeGoogle.Gmail + "threads/t1?format=metadata", Mail.Metadata(
                "t1",
                Mail.Headers("Bob <bob@example.com>", "Project", "Mon, 14 Dec 2026 09:00:00 +0100"),
                Mail.Headers("Anna <anna@example.com>", "Re: Project", "Tue, 15 Dec 2026 10:00:00 +0100")));
        using var output = new MemoryStream();

        await ThreadsJson.WriteSummaries(output, await gmail.Search("ACME", 3, CancellationToken.None), CancellationToken.None);

        Assert.Equal(
            """[{"id":"t1","subject":"Re: Project","from":"Anna \u003Canna@example.com\u003E","date":"Tue, 15 Dec 2026 10:00:00 \u002B0100","snippet":"Kick\u0027s off Monday"}]""",
            Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public async Task AFetchPrintsTheThreadWholeAsJson()
    {
        var payload = $$$"""{"mimeType":"text/plain","filename":"","headers":{{{Mail.Headers("Anna", "Plan", "today")}}},"body":{"data":"{{{Mail.Body("Week one.")}}}"}}""";
        google.Answer(FakeGoogle.Gmail + "threads/t7?format=full", $$"""{"id":"t7","messages":[{"id":"m1","payload":{{payload}}}]}""");
        using var output = new MemoryStream();

        await ThreadsJson.WriteOne(output, await gmail.Fetch("t7", CancellationToken.None), CancellationToken.None);

        Assert.Equal(
            """{"id":"t7","messages":[{"id":"m1","from":"Anna","to":"me@example.com","date":"today","subject":"Plan","body":"Week one."}]}""",
            Encoding.UTF8.GetString(output.ToArray()));
    }

    [Theory]
    [InlineData("search", "work", "ACME", "10")]
    [InlineData("fetch", "work", "t1")]
    [InlineData("threads", "work", "10")]
    public async Task AReadOfAnAccountWithNoTokenExits3(params string[] args)
    {
        using var err = new StringWriter();

        var exit = await Cli.Run(args, new AccountStore(Path.Combine(temp.Root, "none"), temp.Former), Stream.Null, err, CancellationToken.None);

        Assert.Equal(PluginException.LoggedOutExit, exit);
        Assert.StartsWith("brain-gmail: account work has no token", err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AReadOfARevokedTokenExits3()
    {
        using var revoking = new FakeGoogle();
        revoking.Answer(FakeGoogle.Token, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""", HttpStatusCode.BadRequest);
        using var err = new StringWriter();

        var exit = await Cli.Run(["fetch", "work", "t1"], temp.With(TempAccounts.Work), Stream.Null, err, CancellationToken.None, revoking);

        Assert.Equal(PluginException.LoggedOutExit, exit);
        Assert.StartsWith("brain-gmail: Google refused the token of account work", err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyMailboxPrintsNoThread()
    {
        google.Answer(FakeGoogle.Gmail + "threads?maxResults=5", """{"resultSizeEstimate":0}""");
        using var output = new MemoryStream();

        await ThreadsJson.Write(output, await gmail.Newest(5, CancellationToken.None), CancellationToken.None);

        Assert.Equal("[]", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public async Task AThreadOrMessageWithNoIdIsRefused()
    {
        google
            .Answer(FakeGoogle.Gmail + "threads?maxResults=2", """{"threads":[{"id":"t1"}]}""")
            .Answer(FakeGoogle.Gmail + "threads/t1?format=full", """{"id":"t1","messages":[{"payload":{}}]}""")
            .Answer(FakeGoogle.Gmail + "threads?maxResults=1", """{"threads":[{"snippet":"x"}]}""");

        var message = await Assert.ThrowsAsync<PluginException>(() => gmail.Newest(2, CancellationToken.None));
        var thread = await Assert.ThrowsAsync<PluginException>(() => gmail.Newest(1, CancellationToken.None));

        Assert.Equal("Gmail sent a message of thread t1 with no id", message.Message);
        Assert.Equal("Gmail sent a listed thread with no id", thread.Message);
    }

    [Theory]
    [InlineData("0", "limit is 0; it must be 1 to 50")]
    [InlineData("51", "limit is 51; it must be 1 to 50")]
    [InlineData("-3", "limit -3 is not a number of 1 to 50")]
    public async Task ALimitOutside1To50IsRefusedBeforeCallingGmail(string limit, string said)
    {
        using var err = new StringWriter();

        var exit = await Cli.Run(["threads", "work", limit], temp.Store, Stream.Null, err, CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Equal("brain-gmail: " + said + "\n", err.ToString());
        Assert.Empty(google.Requests);
    }
}
