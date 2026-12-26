using System.Text.Json;
using System.Text.Json.Serialization;
using Brain.PluginKit;

namespace Brain.Gmail;

/// <summary>
/// What one account keeps: the OAuth client the user gave, the refresh token a login with it got from Google, once
/// Gmail's profile was read with it the account's address, and the Cloud project the client lives in when it is known.
/// A client given before any login is kept with no refresh token and no address. A file from before the project was
/// kept reads with none.
/// </summary>
internal sealed record StoredAccount(string ClientId, string ClientSecret, string? RefreshToken, string? Address = null, string? Project = null);

/// <summary>The account file's JSON, generated at build time, so a Native AOT build reads and writes it too.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(StoredAccount))]
internal sealed partial class AccountJson : JsonSerializerContext;

/// <summary>
/// The accounts' clients and tokens, one file per account in a directory outside every git repo, both readable only by
/// the user. An account still in the directory that held them before is read and written there until <see cref="Move"/>
/// brings it over, so nothing moves behind the user's back. When both directories hold an account, the store's own
/// counts.
/// </summary>
internal sealed class AccountStore
{
    private readonly PrivateFiles files;
    private readonly FormerFiles former;
    private readonly Lock gate = new();

    public AccountStore(string directory, string formerDirectory)
    {
        files = new PrivateFiles(directory);
        former = new FormerFiles(files, formerDirectory);
    }

    public string Directory => files.Directory;

    /// <summary>
    /// The store under <c>${XDG_CONFIG_HOME:-~/.config}/brain/gmail</c>, which was <c>brain-gmail</c> before.
    /// </summary>
    public static AccountStore ForUser()
    {
        var directory = PrivateFiles.UnderConfig(Path.Combine("brain", "gmail"));
        return new AccountStore(directory, PrivateFiles.UnderConfig("brain-gmail"));
    }

    /// <summary>The file that holds <paramref name="account"/>, or would once it is saved.</summary>
    public string PathOf(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (IsFormer(account.Name))
        {
            return former.PathOf(account.Name);
        }

        return files.PathOf(account.Name);
    }

    /// <summary>The name of every account with a file, a client kept before its login included, sorted.</summary>
    public IReadOnlyList<string> Names() => [.. files.Names().Union(former.Names()).Order(StringComparer.Ordinal)];

    /// <summary>What the former directory holds now, and what <see cref="Move"/> would do with it.</summary>
    public FormerAccounts Former()
    {
        lock (gate)
        {
            var moving = new List<string>();
            var clashing = new List<string>();
            foreach (var name in former.Names())
            {
                if (files.Has(name) && !SameInBoth(name))
                {
                    clashing.Add(name);
                    continue;
                }

                moving.Add(name);
            }

            return new FormerAccounts(former.Directory, moving, clashing, former.Others());
        }
    }

    /// <summary>
    /// Moves the accounts out of the former directory and removes it once it is empty. Each file is whole in the store
    /// before the former one goes, so a move that stops halfway loses nothing and the next one finishes it. Returns
    /// what it found, the files it left included.
    /// </summary>
    public FormerAccounts Move()
    {
        lock (gate)
        {
            var found = Former();
            foreach (var name in found.Moving)
            {
                var from = former.PathOf(name);
                if (!files.Has(name))
                {
                    files.Write(name, File.ReadAllText(from));
                }

                File.Delete(from);
            }

            former.RemoveWhenEmpty();
            return found;
        }
    }

    /// <summary>True when <paramref name="account"/> is logged in: its file holds a refresh token.</summary>
    public bool Has(Account account) => !string.IsNullOrEmpty(Peek(account)?.RefreshToken);

    /// <summary>The address stored for <paramref name="account"/>, or null when it has none or no readable token file.</summary>
    public string? AddressOf(Account account) => Peek(account)?.Address;

    /// <summary>What the token file of <paramref name="account"/> holds, or null when it has none or it does not read.</summary>
    public StoredAccount? Peek(Account account)
    {
        lock (gate)
        {
            var path = PathOf(account);
            if (!File.Exists(path))
            {
                return null;
            }

            return Read(path);
        }
    }

    /// <summary>
    /// Removes the account's client and token, from the former directory too, so an old login does not come back.
    /// Returns the path of each file it deleted, so the user can be told.
    /// </summary>
    public IReadOnlyList<string> Remove(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        lock (gate)
        {
            var deleted = new List<string>();
            if (files.Has(account.Name))
            {
                var path = files.PathOf(account.Name);
                File.Delete(path);
                deleted.Add(path);
            }

            // Asked only now: a file the store's own path linked to stands apart once that link is gone.
            if (former.Has(account.Name))
            {
                var path = former.PathOf(account.Name);
                File.Delete(path);
                deleted.Add(path);
            }

            former.RemoveWhenEmpty();
            return deleted;
        }
    }

    /// <summary>Drops the account's login, its refresh token and the address it read, and keeps its client and project.</summary>
    public void Logout(Account account)
    {
        var stored = Peek(account);
        if (stored is null)
        {
            return;
        }

        Save(account, stored with { RefreshToken = null, Address = null });
    }

    /// <summary>The account's login, or a failure that says how to log it in when it has none.</summary>
    public StoredAccount Load(Account account)
    {
        lock (gate)
        {
            var path = PathOf(account);
            if (!File.Exists(path))
            {
                throw new PluginException($"account {account.Name} has no token: run brain-gmail login {account.Name} <client.json>") { LoggedOut = true };
            }

            var stored = Read(path);
            if (stored is null || string.IsNullOrEmpty(stored.RefreshToken))
            {
                throw new PluginException($"the token file {path} holds no refresh token: run brain-gmail login {account.Name} <client.json> again") { LoggedOut = true };
            }

            return stored;
        }
    }

    /// <summary>Writes the account's login whole, mode 0600 in a directory of mode 0700, in place of what it held.</summary>
    public void Save(Account account, StoredAccount stored)
    {
        ArgumentNullException.ThrowIfNull(account);
        var text = JsonSerializer.Serialize(stored, AccountJson.Default.StoredAccount);
        lock (gate)
        {
            if (IsFormer(account.Name))
            {
                former.Write(account.Name, text);
                return;
            }

            files.Write(account.Name, text);
        }
    }

    /// <summary>True when only the former directory holds the account <paramref name="name"/>.</summary>
    private bool IsFormer(string name) => !files.Has(name) && former.Has(name);

    private bool SameInBoth(string name)
    {
        var kept = File.ReadAllText(files.PathOf(name));
        return kept == File.ReadAllText(former.PathOf(name));
    }

    private static StoredAccount? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), AccountJson.Default.StoredAccount);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
