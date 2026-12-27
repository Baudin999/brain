using System.IO.Pipelines;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Brain.Slack.Tests;

/// <summary>The server end to end: an MCP client talks to it over a pipe, and Slack is the fake.</summary>
public sealed class ServerTests
{
    [Fact]
    public async Task AClientSeesTwoReadOnlyToolsAndReadsAThread()
    {
        using var temp = new TempWorkspaces();
        using var slack = new FakeSlack();
        slack.Answer("conversations.replies", """{"ok":true,"messages":[{"username":"Anna","ts":"1.2","text":"Hello"}]}""");

        await Talk(TempWorkspaces.Acme, temp.LoggedIn(), slack, async client =>
        {
            var tools = await client.ListToolsAsync().ConfigureAwait(false);
            var read = await client.CallToolAsync("fetch", new Dictionary<string, object?> { ["thread"] = "C1/1.2" }).ConfigureAwait(false);

            Assert.Equal("brain-slack-acme", client.ServerInfo?.Name);
            Assert.Equal(["fetch", "search"], tools.Select(tool => tool.Name).Order());
            Assert.All(tools, tool => Assert.Equal(true, tool.ProtocolTool.Annotations?.ReadOnlyHint));
            Assert.All(tools, tool => Assert.Equal(false, tool.ProtocolTool.Annotations?.DestructiveHint));
            Assert.NotEqual(true, read.IsError);
            Assert.Contains("Hello", Assert.IsType<TextContentBlock>(Assert.Single(read.Content)).Text, StringComparison.Ordinal);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ALoginMadeWhileTheServerRunsWorksWithoutARestart()
    {
        using var temp = new TempWorkspaces();
        using var slack = new FakeSlack();
        slack.Answer("assistant.search.context", """{"ok":true,"results":{"messages":[]}}""");

        await Talk(TempWorkspaces.Acme, temp.Store, slack, async client =>
        {
            var query = new Dictionary<string, object?> { ["query"] = "x" };
            var before = await client.CallToolAsync("search", query).ConfigureAwait(false);
            temp.LoggedIn();
            var after = await client.CallToolAsync("search", query).ConfigureAwait(false);

            Assert.Equal(true, before.IsError);
            Assert.Contains("workspace acme has no token: run brain-slack login acme", Assert.IsType<TextContentBlock>(Assert.Single(before.Content)).Text, StringComparison.Ordinal);
            Assert.NotEqual(true, after.IsError);
        }).ConfigureAwait(true);
    }

    /// <summary>Serves <paramref name="workspace"/> to a client over a pipe and runs <paramref name="talk"/>; the server must end once the client is gone, within 30 seconds.</summary>
    private static async Task Talk(Workspace workspace, WorkspaceStore store, FakeSlack slack, Func<McpClient, Task> talk)
    {
        using var http = new HttpClient(slack, disposeHandler: false);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var toServer = new Pipe();
        var toClient = new Pipe();
        var transport = new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using (transport.ConfigureAwait(false))
        {
            await Task.WhenAll(
                SlackServer.Run(workspace, store, http, transport, limit.Token),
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
