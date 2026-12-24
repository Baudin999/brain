using System.Globalization;
using ModelContextProtocol.Server;

namespace Brain.Gmail;

/// <summary>
/// The commands: <c>login</c> runs Google's consent once for an account and stores its token, <c>serve</c> is the MCP
/// server of one account over stdio, as a client starts it, and three reads print JSON for brain: <c>threads</c> the
/// account's newest threads whole, for its mail sync, and <c>search</c> and <c>fetch</c> what the MCP tools of the same
/// names return, for its mail search and fetch. A failure exits 1, and 3 when the account needs a login again.
/// </summary>
internal static class Cli
{
    public const string Usage = """
        usage:
          brain-gmail login <account> <client.json>   let brain-gmail read the account's mail, once
          brain-gmail serve <account>                 serve the account as an MCP server over stdio
          brain-gmail threads <account> <limit>       print the newest 1 to 50 threads whole, as JSON
          brain-gmail search <account> <query> <limit>
                                                      print the 1 to 50 threads a Gmail query matches, as JSON
          brain-gmail fetch <account> <thread-id>     print one thread whole, as JSON
        """;

    /// <summary>The exit of a read whose account has no login that works, so brain can say how to log it in.</summary>
    public const int LoggedOut = 3;

    // navarone: 0000301
    public static async Task<int> Run(IReadOnlyList<string> args, AccountStore store, Stream output, TextWriter err, CancellationToken cancel, HttpMessageHandler? google = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(err);
        try
        {
            if (args is ["login", var account, var client])
            {
                await Login(Account.Parse(account), client, store, err, cancel).ConfigureAwait(false);
                return 0;
            }

            if (args is ["serve", var served])
            {
                await Serve(Account.Parse(served), store, cancel).ConfigureAwait(false);
                return 0;
            }

            var read = await Reads(args, store, output, google, cancel).ConfigureAwait(false);
            if (read is { } exit)
            {
                return exit;
            }

            await err.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }
        catch (GmailException failed)
        {
            await err.WriteLineAsync("brain-gmail: " + failed.Message).ConfigureAwait(false);
            if (failed.LoggedOut)
            {
                return LoggedOut;
            }

            return 1;
        }
    }

    /// <summary>Runs the read that <paramref name="args"/> asks for, threads, search or fetch, and prints its JSON; null when they ask for none.</summary>
    private static async Task<int?> Reads(IReadOnlyList<string> args, AccountStore store, Stream output, HttpMessageHandler? google, CancellationToken cancel)
    {
        if (args is ["threads", var read, var limit])
        {
            var newest = Limit(limit);
            var threads = await Read(Account.Parse(read), store, google, gmail => gmail.Newest(newest, cancel)).ConfigureAwait(false);
            await ThreadsJson.Write(output, threads, cancel).ConfigureAwait(false);
            return 0;
        }

        if (args is ["search", var searched, var query, var most])
        {
            var matching = Limit(most);
            var found = await Read(Account.Parse(searched), store, google, gmail => gmail.Search(query, matching, cancel)).ConfigureAwait(false);
            await ThreadsJson.WriteSummaries(output, found, cancel).ConfigureAwait(false);
            return 0;
        }

        if (args is ["fetch", var fetched, var id])
        {
            var thread = await Read(Account.Parse(fetched), store, google, gmail => gmail.Fetch(id, cancel)).ConfigureAwait(false);
            await ThreadsJson.WriteOne(output, thread, cancel).ConfigureAwait(false);
            return 0;
        }

        return null;
    }

    private static async Task Login(Account account, string clientFile, AccountStore store, TextWriter err, CancellationToken cancel)
    {
        var client = OAuthClient.Read(clientFile);
        using var http = new HttpClient();
        var oauth = new GoogleOAuth(http, TimeProvider.System);
        var grant = await oauth.Login(account, client, null, uri => Tell(err, account, uri), cancel).ConfigureAwait(false);
        store.Save(account, new StoredAccount(client.Id, client.Secret, grant.Refresh, Project: client.Project));
        await err.WriteLineAsync($"brain-gmail: account {account.Name} is logged in, read-only; its token is in {store.PathOf(account)}").ConfigureAwait(false);
    }

    private static async Task Tell(TextWriter err, Account account, Uri consent)
    {
        await err.WriteLineAsync($"Open this URL in a browser, signed in to the Google account for {account.Name}, and allow read-only access:").ConfigureAwait(false);
        await err.WriteLineAsync(consent.AbsoluteUri).ConfigureAwait(false);
    }

    private static async Task Serve(Account account, AccountStore store, CancellationToken cancel)
    {
        using var http = new HttpClient();
        var transport = new StdioServerTransport(account.Server);
        await using (transport.ConfigureAwait(false))
        {
            await GmailServer.Run(account, store, http, transport, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Runs one read of the account's mail, with its own token, the reads the MCP tools make.</summary>
    private static async Task<T> Read<T>(Account account, AccountStore store, HttpMessageHandler? google, Func<GmailApi, Task<T>> read)
    {
        using var http = Client(google);
        var clock = TimeProvider.System;
        using var tokens = new AccessTokens(account, store, new GoogleOAuth(http, clock), clock);
        return await read(new GmailApi(http, tokens)).ConfigureAwait(false);
    }

    /// <summary>A client over <paramref name="google"/>, which the caller keeps, or over the network when there is none.</summary>
    private static HttpClient Client(HttpMessageHandler? google)
    {
        if (google is null)
        {
            return new HttpClient();
        }

        return new HttpClient(google, disposeHandler: false);
    }

    /// <summary>The limit <paramref name="text"/> names, refused when it is not a whole number of 1 to 50.</summary>
    private static int Limit(string text)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var limit))
        {
            throw new GmailException($"limit {text} is not a number of 1 to {GmailTools.MaxLimit}");
        }

        if (limit < 1 || limit > GmailTools.MaxLimit)
        {
            throw new GmailException($"limit is {limit}; it must be 1 to {GmailTools.MaxLimit}");
        }

        return limit;
    }
}
