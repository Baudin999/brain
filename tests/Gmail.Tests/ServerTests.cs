using System.IO.Pipelines;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Brain.Gmail.Tests;

/// <summary>The server end to end: an MCP client talks to it over a pipe, and Google is the fake.</summary>
public sealed class ServerTests
{
    [Fact]
    public async Task AClientSeesTwoReadOnlyToolsAndReadsAThread()
    {
        using var temp = new TempAccounts();
        var message = $$$"""{"mimeType":"text/plain","headers":{{{Mail.Headers("Anna", "Hi", "today")}}},"body":{"data":"{{{Mail.Body("Hello")}}}"}}""";
        using var google = new FakeGoogle();
        google.Refreshes().Answer(FakeGoogle.Gmail + "threads/t1?format=full", $$"""{"id":"t1","messages":[{"id":"m1","payload":{{message}}}]}""");

        await Talk(TempAccounts.Work, temp.With(TempAccounts.Work), google, async client =>
        {
            var tools = await client.ListToolsAsync().ConfigureAwait(false);
            var read = await client.CallToolAsync("fetch", new Dictionary<string, object?> { ["threadId"] = "t1" }).ConfigureAwait(false);

            Assert.Equal("brain-gmail-work", client.ServerInfo?.Name);
            Assert.Equal(["fetch", "search"], tools.Select(tool => tool.Name).Order());
            Assert.All(tools, tool => Assert.Equal(true, tool.ProtocolTool.Annotations?.ReadOnlyHint));
            Assert.All(tools, tool => Assert.Equal(false, tool.ProtocolTool.Annotations?.DestructiveHint));
            Assert.NotEqual(true, read.IsError);
            Assert.Contains("Hello", Assert.IsType<TextContentBlock>(Assert.Single(read.Content)).Text, StringComparison.Ordinal);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ACallOnAnAccountWithoutALoginTellsTheAgentHowToLogIn()
    {
        using var temp = new TempAccounts();
        using var google = new FakeGoogle();

        await Talk(TempAccounts.Private, temp.Store, google, async client =>
        {
            var read = await client.CallToolAsync("search", new Dictionary<string, object?> { ["query"] = "x" }).ConfigureAwait(false);

            Assert.Equal(true, read.IsError);
            Assert.Contains("account private has no token: run brain-gmail login private <client.json>", Assert.IsType<TextContentBlock>(Assert.Single(read.Content)).Text, StringComparison.Ordinal);
            Assert.Empty(google.Requests);
        }).ConfigureAwait(true);
    }

    /// <summary>Serves <paramref name="account"/> to a client over a pipe and runs <paramref name="talk"/>; the server must end once the client is gone, within 30 seconds.</summary>
    private static async Task Talk(Account account, AccountStore store, FakeGoogle google, Func<McpClient, Task> talk)
    {
        using var http = new HttpClient(google, disposeHandler: false);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var toServer = new Pipe();
        var toClient = new Pipe();
        var transport = new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using (transport.ConfigureAwait(false))
        {
            await Task.WhenAll(
                GmailServer.Run(account, store, http, transport, limit.Token),
                Client(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), toServer.Writer, talk)).ConfigureAwait(false);
        }

        Assert.False(limit.IsCancellationRequested, "the server did not end when its client went away");
    }

    /// <summary>Runs <paramref name="talk"/> as a client, then closes its side of the pipe, as a client process does when it exits.</summary>
    private static async Task Client(StreamClientTransport transport, PipeWriter toServer, Func<McpClient, Task> talk)
    {
        try
        {
            var client = await McpClient.CreateAsync(transport).ConfigureAwait(false);
            await using (client.ConfigureAwait(false))
            {
                await talk(client).ConfigureAwait(false);
            }
        }
        finally
        {
            await toServer.CompleteAsync().ConfigureAwait(false);
        }
    }
}
