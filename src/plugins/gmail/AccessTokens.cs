namespace Brain.Gmail;

/// <summary>
/// The access token of one account, refreshed from its stored login when it is about to run out. The login is read at
/// each refresh, so a login run while the server is up takes effect without a restart. <paramref name="first"/> is an
/// access token in hand, such as the one a login just brought back, used until it runs out.
/// </summary>
internal sealed class AccessTokens(Account account, AccountStore store, GoogleOAuth oauth, TimeProvider clock, AccessToken? first = null) : IDisposable
{
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim refreshing = new(1, 1);
    private AccessToken? current = first;

    public Account Account { get; } = account;

    public async Task<string> Current(CancellationToken cancel)
    {
        await refreshing.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (current is null || clock.GetUtcNow() >= current.Expires - Margin)
            {
                current = await oauth.Refresh(Account, store.Load(Account), cancel).ConfigureAwait(false);
            }

            return current.Value;
        }
        finally
        {
            refreshing.Release();
        }
    }

    /// <summary>Forgets the access token, so the next call refreshes it; for when Gmail refused it before it ran out.</summary>
    public void Forget() => current = null;

    public void Dispose() => refreshing.Dispose();
}
