using ModelContextProtocol.Server;

namespace Brain.Gmail;

/// <summary>
/// The two commands: <c>login</c> runs Google's consent once for an account and stores its token, and <c>serve</c> is
/// the MCP server of one account over stdio, as a client starts it.
/// </summary>
internal static class Cli
{
    public const string Usage = """
        usage:
          brain-gmail login <account> <client.json>   let brain-gmail read the account's mail, once
          brain-gmail serve <account>                 serve the account as an MCP server over stdio
        """;

    public static async Task<int> Run(IReadOnlyList<string> args, AccountStore store, TextWriter err, CancellationToken cancel)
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
}
