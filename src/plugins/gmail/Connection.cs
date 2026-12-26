using Brain.PluginKit;

namespace Brain.Gmail;

/// <summary>How one account's connection to Gmail stands, as a check found it.</summary>
internal enum Health
{
    /// <summary>The account is logged in and a read of its mail went through.</summary>
    Working,

    /// <summary>The account has no token: it was never logged in.</summary>
    NoToken,

    /// <summary>The Gmail API is not enabled in the project of the user's OAuth client.</summary>
    ApiDisabled,

    /// <summary>The login did not grant read-only mail, so the consent must run again.</summary>
    ScopeMissing,

    /// <summary>Google refused the token: it was revoked or expired, and the account must log in again.</summary>
    TokenRevoked,

    /// <summary>The address is another account's already: one address has one local name.</summary>
    Duplicate,

    /// <summary>Google logged in another account than the address the connection is for.</summary>
    WrongAccount,

    /// <summary>Anything else, such as Google out of reach; the detail says what.</summary>
    Failed,
}

/// <summary>What a check of one account found: its health, its address once known, what to tell the user and the page that fixes it.</summary>
internal sealed record ConnectionCheck(Health Health, string? Address, string Detail, Uri? FixPage = null);

/// <summary>
/// Checks one account the way the server will use it: the token refreshes, Gmail's profile names the account's
/// address, which is stored beside the token, and one read of the mailbox goes through. Each refusal Google gives is
/// told as the <see cref="Health"/> that names its fix. One address has one local name: a second name for it is refused.
/// A connection made for one address is refused when its token reads another.
/// </summary>
internal static class Connection
{
    private const string Disabled = "SERVICE_DISABLED";
    private const string NotConfigured = "accessNotConfigured";
    private const string ScopeInsufficient = "ACCESS_TOKEN_SCOPE_INSUFFICIENT";
    private const string InsufficientPermissions = "insufficientPermissions";
    private const string InvalidGrant = "invalid_grant";

    /// <param name="expected">The address the connection is for, or null when it names none.</param>
    // navarone: 0000255
    public static async Task<ConnectionCheck> Check(Account account, AccountStore store, string? expected, HttpClient http, TimeProvider clock, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(store);
        if (!store.Has(account))
        {
            return new ConnectionCheck(Health.NoToken, null, $"account {account.Name} is not logged in yet");
        }

        using var tokens = new AccessTokens(account, store, new GoogleOAuth(http, clock), clock);
        var gmail = new GmailApi(http, tokens);
        var address = store.AddressOf(account);
        try
        {
            var read = address is null;
            address ??= await gmail.Address(cancel).ConfigureAwait(false);
            if (Mismatch(account, store, address, expected) is { } mismatch)
            {
                return mismatch;
            }

            if (read)
            {
                store.Save(account, store.Load(account) with { Address = address });
            }

            await gmail.Probe(cancel).ConfigureAwait(false);
            return new ConnectionCheck(Health.Working, address, $"{address} reads, read-only");
        }
        catch (PluginException refused)
        {
            return Refusal(refused, address);
        }
    }

    /// <summary>
    /// Why a token that reads <paramref name="address"/> cannot be <paramref name="account"/>'s: Google logged in another
    /// account than the <paramref name="expected"/> one, or another name holds the address already. Null when it can.
    /// </summary>
    public static ConnectionCheck? Mismatch(Account account, AccountStore store, string address, string? expected)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (expected is not null && !string.Equals(address, expected, StringComparison.OrdinalIgnoreCase))
        {
            return new ConnectionCheck(Health.WrongAccount, address, $"Google logged in {address}, not {expected}");
        }

        if (Owner(store, account, address) is { } owner)
        {
            return new ConnectionCheck(Health.Duplicate, address, $"{address} is connected as {owner} already; one address has one name");
        }

        return null;
    }

    /// <summary>The other account that has <paramref name="address"/> stored, or null when none has.</summary>
    public static string? Owner(AccountStore store, Account account, string address)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(account);
        foreach (var name in store.Names())
        {
            if (name == account.Name)
            {
                continue;
            }

            if (string.Equals(store.AddressOf(Account.Parse(name)), address, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>Gmail's refusal <paramref name="refused"/> as the health that names its fix, for the account at <paramref name="address"/>.</summary>
    public static ConnectionCheck Refusal(PluginException refused, string? address)
    {
        ArgumentNullException.ThrowIfNull(refused);
        if (refused.SourceError == InvalidGrant)
        {
            return new ConnectionCheck(Health.TokenRevoked, address, refused.Message);
        }

        if (refused.SourceError is Disabled or NotConfigured)
        {
            return new ConnectionCheck(Health.ApiDisabled, address, refused.Message, refused.FixPage);
        }

        if (refused.SourceError is ScopeInsufficient or InsufficientPermissions)
        {
            return new ConnectionCheck(Health.ScopeMissing, address, refused.Message);
        }

        return new ConnectionCheck(Health.Failed, address, refused.Message);
    }
}
