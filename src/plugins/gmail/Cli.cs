using System.Globalization;
using ModelContextProtocol.Server;

namespace Brain.Gmail;

/// <summary>
/// The three commands: <c>login</c> runs Google's consent once for an account and stores its token, <c>serve</c> is
/// the MCP server of one account over stdio, as a client starts it, and <c>threads</c> prints the account's newest
/// threads whole as JSON, for brain's mail sync.
/// </summary>
internal static class Cli
{
    public const string Usage = """
        usage:
          brain-gmail login <account> <client.json>   let brain-gmail read the account's mail, once
          brain-gmail serve <account>                 serve the account as an MCP server over stdio
          brain-gmail threads <account> <limit>       print the newest 1 to 50 threads whole, as JSON
        """;

    // navarone: 0000292
    public static async Task<int> Run(IReadOnlyList<string> args, AccountStore store, Stream output, TextWriter err, CancellationToken cancel)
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

            if (args is ["threads", var read, var limit])
            {
                await Threads(Account.Parse(read), Limit(limit), store, output, cancel).ConfigureAwait(false);
                return 0;
            }

            await err.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }
        catch (GmailException failed)
        {
            await err.WriteLineAsync("brain-gmail: " + failed.Message).ConfigureAwait(false);
            return 1;
        }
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

    private static async Task Threads(Account account, int limit, AccountStore store, Stream output, CancellationToken cancel)
    {
        using var http = new HttpClient();
        var clock = TimeProvider.System;
        using var tokens = new AccessTokens(account, store, new GoogleOAuth(http, clock), clock);
        var threads = await new GmailApi(http, tokens).Newest(limit, cancel).ConfigureAwait(false);
        await ThreadsJson.Write(output, threads, cancel).ConfigureAwait(false);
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
