namespace Brain.Gmail.Tests;

/// <summary>An account store in a temp directory, removed with the test.</summary>
internal sealed class TempAccounts : IDisposable
{
    public TempAccounts()
    {
        Root = Directory.CreateTempSubdirectory("brain-gmail-").FullName;
        Former = Path.Combine(Root, "brain-gmail");
        Store = new AccountStore(Path.Combine(Root, "brain", "gmail"), Former);
    }

    public static Account Work { get; } = Account.Parse("work");

    public static Account Private { get; } = Account.Parse("private");

    public string Root { get; }

    /// <summary>The directory that held the accounts before.</summary>
    public string Former { get; }

    public AccountStore Store { get; }

    /// <summary>The store with <paramref name="account"/> logged in.</summary>
    public AccountStore With(Account account)
    {
        Store.Save(account, new StoredAccount("client-id", "client-secret", "refresh-1"));
        return Store;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
