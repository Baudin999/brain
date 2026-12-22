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

    /// <summary>Anything else, such as Google out of reach; the detail says what.</summary>
    Failed,
}

/// <summary>What a check of one account found: its health, its address once known, what to tell the user and the page that fixes it.</summary>
internal sealed record ConnectionCheck(Health Health, string? Address, string Detail, Uri? FixPage = null);

/// <summary>
/// Checks one account the way the server will use it: the token refreshes, Gmail's profile names the account's
/// address, which is stored beside the token, and one read of the mailbox goes through. Each refusal Google gives is
/// told as the <see cref="Health"/> that names its fix. One address has one local name: a second name for it is refused.
/// </summary>
internal static class Connection
{
    private const string Disabled = "SERVICE_DISABLED";
    private const string NotConfigured = "accessNotConfigured";
    private const string ScopeInsufficient = "ACCESS_TOKEN_SCOPE_INSUFFICIENT";
    private const string InsufficientPermissions = "insufficientPermissions";
    private const string InvalidGrant = "invalid_grant";

    // navarone: 0000255
    public static async Task<ConnectionCheck> Check(Account account, AccountStore store, HttpClient http, TimeProvider clock, CancellationToken cancel)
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
            if (address is null)
            {
                address = await gmail.Address(cancel).ConfigureAwait(false);
                if (Owner(store, account, address) is { } owner)
                {
                    return new ConnectionCheck(Health.Duplicate, address, $"{address} is connected as {owner} already; one address has one name");
                }

                store.Save(account, store.Load(account) with { Address = address });
            }

            await gmail.Probe(cancel).ConfigureAwait(false);
            return new ConnectionCheck(Health.Working, address, $"{address} reads, read-only");
        }
        catch (GmailException refused)
        {
            return Refusal(refused, address);
        }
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

    private static ConnectionCheck Refusal(GmailException refused, string? address)
    {
        if (refused.GoogleError == InvalidGrant)
        {
            return new ConnectionCheck(Health.TokenRevoked, address, refused.Message);
        }

        if (refused.GmailReason is Disabled or NotConfigured)
        {
            return new ConnectionCheck(Health.ApiDisabled, address, refused.Message, refused.FixPage);
        }

        if (refused.GmailReason is ScopeInsufficient or InsufficientPermissions)
        {
            return new ConnectionCheck(Health.ScopeMissing, address, refused.Message);
        }

        return new ConnectionCheck(Health.Failed, address, refused.Message);
    }
}
