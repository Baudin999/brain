using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Brain.Mail;

/// <summary>
/// One classified thread as the store keeps it: the account and Gmail's thread id, the id of the latest message it was
/// classified at, the subject, sender and date of that message, the classification and when it was synced.
/// </summary>
internal sealed record StoredThread(
    string Account,
    string Id,
    string Latest,
    string Subject,
    string Sender,
    string Date,
    Classification Classification,
    DateTimeOffset Synced)
{
    /// <summary>The ref an edge or a connector reads the thread by, such as <c>gmail-work:18c3fa2b9e0d1a2f</c>.</summary>
    public string Ref => MailStore.Scheme(Account) + ":" + Id;

    /// <summary>The thread in one line: its ref, <c>[alert]</c> when it is one, its category and its subject.</summary>
    public string Line
    {
        get
        {
            var alert = string.Empty;
            if (Classification.Alert)
            {
                alert = "[alert] ";
            }

            return $"{Ref}  {alert}{Classification.Category}  {Subject}";
        }
    }
}

/// <summary>
/// The mail store: one SQLite file, <c>cache/email.sql3</c> under the brain home, which is gitignored, so mail never
/// lands in git. It holds one row per classified thread. It is a store, not a cache to rebuild, but losing it costs only
/// a sync. It is not the graph: nothing here is a node.
/// </summary>
internal sealed class MailStore : IDisposable
{
    public const string FileName = "email.sql3";

    private const string SchemePrefix = "gmail-";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS thread (
            account TEXT NOT NULL, id TEXT NOT NULL, latest TEXT NOT NULL, subject TEXT NOT NULL, sender TEXT NOT NULL,
            date TEXT NOT NULL, alert INTEGER NOT NULL, category TEXT NOT NULL, summary TEXT NOT NULL, synced TEXT NOT NULL,
            PRIMARY KEY (account, id));
        """;

    private const string Columns = "account, id, latest, subject, sender, date, alert, category, summary, synced";
    private const string SelectOne = "SELECT " + Columns + " FROM thread WHERE account = $account AND id = $id";

    private const string Upsert = "INSERT OR REPLACE INTO thread (" + Columns + ") "
        + "VALUES ($account, $id, $latest, $subject, $sender, $date, $alert, $category, $summary, $synced)";

    /// <summary>
    /// The threads with no word of the JSON array $words missing from their subject, sender or summary, the latest
    /// synced first; a blocked thread never matches.
    /// </summary>
    private const string SelectMatching = "SELECT " + Columns + " FROM thread WHERE category <> $blocked AND NOT EXISTS ("
        + "SELECT 1 FROM json_each($words) WHERE instr(lower(subject || ' ' || sender || ' ' || summary), lower(json_each.value)) = 0) "
        + "ORDER BY synced DESC LIMIT $limit";

    private readonly SqliteConnection connection;

    private MailStore(SqliteConnection connection) => this.connection = connection;

    public static string PathIn(string home) => Path.Combine(home, Layout.CacheDir, FileName);

    /// <summary>The scheme of an account's refs, such as <c>gmail-work</c>.</summary>
    public static string Scheme(string account) => SchemePrefix + account;

    /// <summary>Opens the store of <paramref name="home"/>, creating it when there is none.</summary>
    public static MailStore Open(string home)
    {
        var path = PathIn(home);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var store = Connect(path, SqliteOpenMode.ReadWriteCreate);
        using var command = store.connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();
        return store;
    }

    /// <summary>Opens the store of <paramref name="home"/> to read; null when there is none, so a read never creates one.</summary>
    public static MailStore? Existing(string home)
    {
        var path = PathIn(home);
        if (!File.Exists(path))
        {
            return null;
        }

        return Connect(path, SqliteOpenMode.ReadOnly);
    }

    /// <summary>The stored thread <paramref name="id"/> of <paramref name="account"/>; null when it was never stored.</summary>
    public StoredThread? Of(string account, string id)
    {
        using var command = connection.CreateCommand();
        command.CommandText = SelectOne;
        command.Parameters.AddWithValue("$account", account);
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return Row(reader);
    }

    public void Save(StoredThread thread)
    {
        ArgumentNullException.ThrowIfNull(thread);
        using var command = connection.CreateCommand();
        command.CommandText = Upsert;
        command.Parameters.AddWithValue("$account", thread.Account);
        command.Parameters.AddWithValue("$id", thread.Id);
        command.Parameters.AddWithValue("$latest", thread.Latest);
        command.Parameters.AddWithValue("$subject", thread.Subject);
        command.Parameters.AddWithValue("$sender", thread.Sender);
        command.Parameters.AddWithValue("$date", thread.Date);
        command.Parameters.AddWithValue("$alert", thread.Classification.Alert ? 1 : 0);
        command.Parameters.AddWithValue("$category", thread.Classification.Category);
        command.Parameters.AddWithValue("$summary", thread.Classification.Summary);
        command.Parameters.AddWithValue("$synced", thread.Synced.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The threads that hold every one of <paramref name="words"/> in their subject, sender or summary, ignoring ASCII
    /// case, the latest synced first, at most <paramref name="limit"/>. A blocked thread is never among them.
    /// </summary>
    public List<StoredThread> Search(IReadOnlyList<string> words, int limit)
    {
        ArgumentNullException.ThrowIfNull(words);
        var array = new JsonArray();
        foreach (var word in words)
        {
            array.Add(JsonValue.Create(word));
        }

        using var command = connection.CreateCommand();
        command.CommandText = SelectMatching;
        command.Parameters.AddWithValue("$blocked", Classification.Blocked);
        command.Parameters.AddWithValue("$words", array.ToJsonString());
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var found = new List<StoredThread>();
        while (reader.Read())
        {
            found.Add(Row(reader));
        }

        return found;
    }

    public void Dispose() => connection.Dispose();

    private static MailStore Connect(string path, SqliteOpenMode mode)
    {
        var source = new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString();
        var connection = new SqliteConnection(source);
        try
        {
            connection.Open();
            return new MailStore(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static StoredThread Row(SqliteDataReader reader)
    {
        var classification = new Classification(reader.GetInt64(6) != 0, reader.GetString(7), reader.GetString(8));
        var synced = DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        return new StoredThread(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), classification, synced);
    }
}
