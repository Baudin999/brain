using System.Text;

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

        var message = await Assert.ThrowsAsync<GmailException>(() => gmail.Newest(2, CancellationToken.None));
        var thread = await Assert.ThrowsAsync<GmailException>(() => gmail.Newest(1, CancellationToken.None));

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
