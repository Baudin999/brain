using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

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
/// the user.
/// </summary>
internal sealed class AccountStore
{
    private const string Extension = ".json";
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateDir = PrivateFile | UnixFileMode.UserExecute;

    public AccountStore(string directory) => Directory = directory;

    public string Directory { get; }

    /// <summary>The store under <c>${XDG_CONFIG_HOME:-~/.config}/brain-gmail</c>.</summary>
    public static AccountStore ForUser()
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(config))
        {
            config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return new AccountStore(Path.Combine(config, "brain-gmail"));
    }

    public string PathOf(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return Path.Combine(Directory, account.Name + Extension);
    }

    /// <summary>The name of every account with a file, a client kept before its login included, sorted.</summary>
    public IReadOnlyList<string> Names()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        var names = new List<string>();
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*" + Extension))
        {
            names.Add(Path.GetFileNameWithoutExtension(file));
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>True when <paramref name="account"/> is logged in: its file holds a refresh token.</summary>
    public bool Has(Account account) => !string.IsNullOrEmpty(Peek(account)?.RefreshToken);

    /// <summary>The address stored for <paramref name="account"/>, or null when it has none or no readable token file.</summary>
    public string? AddressOf(Account account) => Peek(account)?.Address;

    /// <summary>What the token file of <paramref name="account"/> holds, or null when it has none or it does not read.</summary>
    public StoredAccount? Peek(Account account)
    {
        var path = PathOf(account);
        if (!File.Exists(path))
        {
            return null;
        }

        return Read(path);
    }

    /// <summary>Removes the account's file, its client and its token, when there is one.</summary>
    public void Remove(Account account)
    {
        var path = PathOf(account);
        if (File.Exists(path))
        {
            File.Delete(path);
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
        var path = PathOf(account);
        if (!File.Exists(path))
        {
            throw new GmailException($"account {account.Name} has no token: run brain-gmail login {account.Name} <client.json>") { LoggedOut = true };
        }

        var stored = Read(path);
        if (stored is null || string.IsNullOrEmpty(stored.RefreshToken))
        {
            throw new GmailException($"the token file {path} holds no refresh token: run brain-gmail login {account.Name} <client.json> again") { LoggedOut = true };
        }

        return stored;
    }

    /// <summary>Writes the account's login whole, mode 0600 in a directory of mode 0700, in place of what it held.</summary>
    public void Save(Account account, StoredAccount stored)
    {
        var path = PathOf(account);
        CreatePrivateDirectory();
        var temp = path + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
        try
        {
            WritePrivate(temp, JsonSerializer.Serialize(stored, AccountJson.Default.StoredAccount));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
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

    private void CreatePrivateDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(Directory);
            return;
        }

        System.IO.Directory.CreateDirectory(Directory, PrivateDir);
        File.SetUnixFileMode(Directory, PrivateDir);
    }

    private static void WritePrivate(string path, string text)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = PrivateFile;
        }

        using var writer = new StreamWriter(path, options);
        writer.Write(text);
    }
}
