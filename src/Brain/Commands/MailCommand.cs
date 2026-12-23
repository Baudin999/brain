using Brain.Mail;

namespace Brain.Commands;

/// <summary>
/// <c>brain mail</c> reads Gmail through the brain-gmail plugin, which holds the token and the read-only login. The
/// plugin refuses an account that is not lowercase-hyphenated and a limit outside 1 to 50, so the rules live in one
/// place. Nothing here can write, send or delete mail: the plugin has only reads.
/// <list type="bullet">
/// <item><c>sync &lt;account&gt; [--limit N]</c> classifies and summarises each of the newest threads that is new or
/// has a new latest message since it was stored, in the mail store, and prints one line each. A thread the model cannot
/// classify is told as failed and not stored, and the sync goes on with the rest; any failure makes the exit 1. It
/// writes no node.</item>
/// <item><c>search &lt;scheme&gt; &lt;words...&gt; [--limit N]</c> lists the threads a Gmail query matches, one line
/// each, under the line that names mail untrusted.</item>
/// <item><c>fetch &lt;scheme&gt;:&lt;thread-id&gt;</c> prints one thread whole as plain text, under the same line.</item>
/// </list>
/// A scheme is a connector of <c>connectors.tsv</c> whose server is a brain-gmail account's.
/// </summary>
internal static class MailCommand
{
    public const string Name = "mail";
    public const string DefaultLimit = "20";
    public const string DefaultSearchLimit = "10";

    private const string Sync = "sync";
    private const string Search = "search";
    private const string Fetch = "fetch";
    private const string LimitOption = "limit";
    private const string GmailServer = "brain-gmail-";
    private const string Gap = "  ";
    private const char RefSeparator = ':';
    private static readonly string Usage = Help.UsageOf(Name);

    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        var options = Options.Parse(arguments, LimitOption);
        var limit = options.Get(LimitOption);
        if (options.Positional is [Sync, var account])
        {
            return SyncAll(env, account, limit ?? DefaultLimit);
        }

        if (options.Positional is [Search, var scheme, _, ..])
        {
            var words = options.Positional.Skip(2);
            return SearchMail(env, scheme, string.Join(' ', words), limit ?? DefaultSearchLimit);
        }

        if (options.Positional is [Fetch, var reference] && limit is null)
        {
            return FetchThread(env, reference);
        }

        throw BrainException.Usage(Usage);
    }

    /// <summary>The brain-gmail plugin beside brain, refused when it is not built.</summary>
    private static string Plugin(BrainEnv env)
    {
        if (env.Gmail is null)
        {
            throw new BrainException("brain-gmail is not built beside brain; ./install.sh builds it when it connects a Gmail account");
        }

        return env.Gmail;
    }

    // navarone: 0000294
    private static int SyncAll(BrainEnv env, string account, string limit)
    {
        var threads = GmailThreads.Newest(Plugin(env), account, limit);
        using var store = MailStore.Open(env.Home);
        var failed = 0;
        foreach (var thread in threads)
        {
            if (!SyncOne(env, store, account, thread))
            {
                failed++;
            }
        }

        if (failed > 0)
        {
            return ExitCodes.Failure;
        }

        return ExitCodes.Ok;
    }

    private static int SearchMail(BrainEnv env, string scheme, string query, string limit)
    {
        var account = AccountOf(env, scheme);
        var threads = GmailThreads.Search(Plugin(env), account, query, limit);
        if (threads.Count == 0)
        {
            env.Out.WriteLine($"no thread in {scheme} matches {MailText.Line(query)}");
            return ExitCodes.Ok;
        }

        env.Out.WriteLine(MailLookup.Banner);
        foreach (var thread in threads)
        {
            var line = string.Join(Gap, scheme + RefSeparator + thread.Id, MailText.Line(thread.Date), MailText.Line(thread.From), MailText.Line(thread.Subject));
            env.Out.WriteLine(line + ": " + MailText.Line(thread.Snippet));
        }

        return ExitCodes.Ok;
    }

    private static int FetchThread(BrainEnv env, string reference)
    {
        var separator = reference.IndexOf(RefSeparator, StringComparison.Ordinal);
        if (separator <= 0 || separator == reference.Length - 1)
        {
            throw new BrainException($"{reference} is not <scheme>:<thread-id>, such as gmail-work:18c3fa2b9e0d1a2f");
        }

        var scheme = reference[..separator];
        var id = reference[(separator + 1)..];
        var account = AccountOf(env, scheme);
        var thread = GmailThreads.Fetch(Plugin(env), account, id);
        env.Out.WriteLine(MailLookup.Banner);
        env.Out.WriteLine(scheme + RefSeparator + MailText.Line(thread.Id));
        foreach (var message in thread.Messages)
        {
            env.Out.WriteLine();
            env.Out.WriteLine("from: " + MailText.Line(message.From));
            env.Out.WriteLine("to: " + MailText.Line(message.To));
            env.Out.WriteLine("date: " + MailText.Line(message.Date));
            env.Out.WriteLine("subject: " + MailText.Line(message.Subject));
            env.Out.WriteLine();
            foreach (var line in message.Body.ReplaceLineEndings("\n").Split('\n'))
            {
                env.Out.WriteLine(MailText.Line(line));
            }
        }

        return ExitCodes.Ok;
    }

    /// <summary>
    /// The brain-gmail account the connector <paramref name="scheme"/> reads, from the server connectors.tsv names for
    /// it; refused with the registered schemes when it has none, and when its server is not a brain-gmail account's.
    /// </summary>
    private static string AccountOf(BrainEnv env, string scheme)
    {
        var connectors = Connectors.Load(env.Home);
        var connector = connectors.Of(scheme);
        if (connector is null)
        {
            throw new BrainException(Unknown(scheme, connectors));
        }

        if (!connector.Server.StartsWith(GmailServer, StringComparison.Ordinal))
        {
            throw new BrainException($"{scheme} is read through {connector.Server}, not a brain-gmail account; brain mail reads only Gmail");
        }

        return connector.Server[GmailServer.Length..];
    }

    private static string Unknown(string scheme, Connectors connectors)
    {
        var schemes = connectors.All.Select(connector => connector.Scheme).ToList();
        if (schemes.Count == 0)
        {
            return $"no connector {scheme}: none is registered in {Connectors.FileName}; ./install.sh, then 3, connects a Gmail account";
        }

        return $"no connector {scheme} in {Connectors.FileName}; the registered ones are {string.Join(", ", schemes)}";
    }

    /// <summary>Prints the thread's line, classifying and storing it first when it is new or changed; false when it failed.</summary>
    private static bool SyncOne(BrainEnv env, MailStore store, string account, MailThread thread)
    {
        var reference = MailStore.Scheme(account) + ":" + thread.Id;
        if (thread.Messages.Count == 0)
        {
            env.Out.WriteLine($"{reference}  failed: the thread has no message");
            return false;
        }

        var latest = thread.Messages[^1];
        var stored = store.Of(account, thread.Id);
        if (stored is not null && stored.Latest == latest.Id)
        {
            env.Out.WriteLine(stored.Line);
            return true;
        }

        Classification classification;
        try
        {
            classification = MailClassifier.Classify(env.Models, env.Home, reference, thread);
        }
        catch (BrainException refused)
        {
            env.Out.WriteLine($"{reference}  failed: {refused.Message}");
            return false;
        }

        var subject = MailText.Line(latest.Subject);
        var sender = MailText.Line(latest.From);
        var date = MailText.Line(latest.Date);
        var synced = new StoredThread(account, thread.Id, latest.Id, subject, sender, date, classification, DateTimeOffset.UtcNow);
        store.Save(synced);
        env.Out.WriteLine(synced.Line);
        return true;
    }
}
