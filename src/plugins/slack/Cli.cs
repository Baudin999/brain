using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace Brain.Slack;

/// <summary>
/// The commands: <c>login</c> checks a user token and stores it, <c>serve</c> is the MCP server of one workspace over
/// stdio, as a client starts it, and <c>search</c> and <c>fetch</c> print what the MCP tools of the same names return, as
/// JSON for brain. A failure exits 1, and 3 when the workspace needs a login again.
/// </summary>
internal static class Cli
{
    public const string Usage = """
        usage:
          brain-slack login <workspace>                    store the workspace's user token (xoxp-), read from stdin
          brain-slack serve <workspace>                    serve the workspace as an MCP server over stdio
          brain-slack search <workspace> <query> <limit>   print the 1 to 20 messages that match best, as JSON
          brain-slack fetch <workspace> <thread>           print one thread whole, as JSON; <thread> is
                                                           <channel-id>/<thread-ts> or a link to a message
        """;

    /// <summary>The exit of a read whose workspace has no login that works, so brain can say how to log it in.</summary>
    public const int LoggedOut = 3;

    /// <param name="readToken">Reads the token a login stores; no other command calls it.</param>
    /// <param name="slack">What answers for Slack in a test, or null for the network.</param>
    // navarone: 0000309
    public static async Task<int> Run(IReadOnlyList<string> args, WorkspaceStore store, Func<string?> readToken, Stream output, TextWriter err, CancellationToken cancel, HttpMessageHandler? slack = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(readToken);
        ArgumentNullException.ThrowIfNull(err);
        using var http = Client(slack);
        try
        {
            switch (args)
            {
                case ["login", var name]:
                    await Login(Workspace.Parse(name), store, readToken, http, err, cancel).ConfigureAwait(false);
                    return 0;
                case ["serve", var name]:
                    await Serve(Workspace.Parse(name), store, http, cancel).ConfigureAwait(false);
                    return 0;
                case ["search", var name, var query, var limit]:
                    var found = await Reads(name, store, http).Search(query, Limit(limit), cancel).ConfigureAwait(false);
                    await JsonSerializer.SerializeAsync(output, found, ReadsJson.Default.IReadOnlyListFoundMessage, cancel).ConfigureAwait(false);
                    return 0;
                case ["fetch", var name, var thread]:
                    var whole = await Reads(name, store, http).Fetch(ThreadId.Parse(thread), cancel).ConfigureAwait(false);
                    await JsonSerializer.SerializeAsync(output, whole, ReadsJson.Default.SlackThread, cancel).ConfigureAwait(false);
                    return 0;
                default:
                    await err.WriteLineAsync(Usage).ConfigureAwait(false);
                    return 2;
            }
        }
        catch (SlackException failed)
        {
            await err.WriteLineAsync("brain-slack: " + failed.Message).ConfigureAwait(false);
            if (failed.LoggedOut)
            {
                return LoggedOut;
            }

            return 1;
        }
    }

    /// <summary>Stores the token <paramref name="readToken"/> gives, once Slack said whose it is. A refused token leaves the store as it was.</summary>
    private static async Task Login(Workspace workspace, WorkspaceStore store, Func<string?> readToken, HttpClient http, TextWriter err, CancellationToken cancel)
    {
        var token = UserToken.Read(readToken());
        if (token is null)
        {
            throw new SlackException("stdin holds no Slack user token: a user token starts with xoxp-, and a bot or app token is refused. Nothing was stored");
        }

        var slack = new SlackClient(http, workspace, () => token);
        using var owner = await slack.AuthTest(cancel).ConfigureAwait(false);
        store.Save(workspace, token);
        var team = Json.Text(owner.RootElement, "team");
        var user = Json.Text(owner.RootElement, "user");
        await err.WriteLineAsync($"brain-slack: workspace {workspace.Name} is logged in to {team} as {user}; its token is in {store.PathOf(workspace)}").ConfigureAwait(false);
    }

    private static async Task Serve(Workspace workspace, WorkspaceStore store, HttpClient http, CancellationToken cancel)
    {
        var transport = new StdioServerTransport(workspace.Server);
        await using (transport.ConfigureAwait(false))
        {
            await SlackServer.Run(workspace, store, http, transport, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>The reads of the workspace <paramref name="name"/> with its stored token, the ones the MCP tools make.</summary>
    private static SlackReads Reads(string name, WorkspaceStore store, HttpClient http)
    {
        var workspace = Workspace.Parse(name);
        return new SlackReads(new SlackClient(http, workspace, () => store.Load(workspace)));
    }

    /// <summary>A client over <paramref name="slack"/>, which the caller keeps, or over the network when there is none.</summary>
    private static HttpClient Client(HttpMessageHandler? slack)
    {
        if (slack is null)
        {
            return new HttpClient();
        }

        return new HttpClient(slack, disposeHandler: false);
    }

    private static int Limit(string text)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var limit))
        {
            throw new SlackException($"limit {text} is not a number of 1 to {SlackReads.MaxLimit}");
        }

        return limit;
    }
}
