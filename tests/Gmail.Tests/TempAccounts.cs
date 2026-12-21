namespace Brain.Gmail.Tests;

/// <summary>An account store in a temp directory, removed with the test.</summary>
internal sealed class TempAccounts : IDisposable
{
    public TempAccounts()
    {
        Root = Directory.CreateTempSubdirectory("brain-gmail-").FullName;
        Store = new AccountStore(Path.Combine(Root, "brain-gmail"));
    }

    public string Root { get; }

    public AccountStore Store { get; }

    /// <summary>The store with <paramref name="account"/> logged in.</summary>
    public AccountStore With(string account)
    {
        Store.Save(account, new StoredAccount("client-id", "client-secret", "refresh-1"));
        return Store;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
