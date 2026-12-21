using System.Globalization;
using System.Text.Json;

namespace Brain.Gmail;

/// <summary>What one account's login leaves behind: the OAuth client it ran from and the refresh token Google gave.</summary>
internal sealed record StoredAccount(string ClientId, string ClientSecret, string RefreshToken);

/// <summary>
/// The accounts' tokens, one file per account in a directory outside every git repo, both readable only by the user.
/// </summary>
internal sealed class AccountStore
{
    private const string Extension = ".json";
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateDir = PrivateFile | UnixFileMode.UserExecute;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, WriteIndented = true };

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

    /// <summary>The account's login, or a failure that says how to log it in when it has none.</summary>
    public StoredAccount Load(Account account)
    {
        var path = PathOf(account);
        if (!File.Exists(path))
        {
            throw new GmailException($"account {account.Name} has no token: run brain-gmail login {account.Name} <client.json>");
        }

        var stored = Read(path);
        if (stored is null || string.IsNullOrEmpty(stored.RefreshToken))
        {
            throw new GmailException($"the token file {path} holds no refresh token: run brain-gmail login {account.Name} <client.json> again");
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
            WritePrivate(temp, JsonSerializer.Serialize(stored, Json));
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
            return JsonSerializer.Deserialize<StoredAccount>(File.ReadAllText(path), Json);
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
