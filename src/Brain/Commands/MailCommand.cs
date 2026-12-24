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
    private const string Gap = "  ";
    private static readonly string Usage = Help.UsageOf(Name);

    // navarone: 0000294
    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        var options = Options.Parse(arguments, LimitOption);
        var positional = options.Positional;
        if (positional is [Sync, var account])
        {
            return SyncAll(env, account, Limit(options, DefaultLimit));
        }

        if (positional is [Search, var scheme, _, ..])
        {
            var query = string.Join(' ', positional.Skip(2));
            return SearchMail(env, scheme, query, Limit(options, DefaultSearchLimit));
        }

        if (positional is [Fetch, var reference])
        {
            return FetchThread(env, reference, options);
        }

        throw BrainException.Usage(Usage);
    }

    /// <summary>The --limit given, as typed, or <paramref name="otherwise"/>.</summary>
    private static string Limit(Options options, string otherwise) => options.Get(LimitOption) ?? otherwise;

    /// <summary>The brain-gmail plugin beside brain, refused when it is not built.</summary>
    private static string Plugin(BrainEnv env)
    {
        if (env.Gmail is null)
        {
            throw new BrainException("brain-gmail is not built beside brain; ./install.sh builds it when it connects a Gmail account");
        }

        return env.Gmail;
    }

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
        var account = GmailAccounts.AccountOf(Connectors.Load(env.Home), scheme);
        var threads = GmailThreads.Search(Plugin(env), account, query, limit);
        if (threads.Count == 0)
        {
            env.Out.WriteLine($"no thread in {scheme} matches {MailText.Line(query)}");
            return ExitCodes.Ok;
        }

        env.Out.WriteLine(MailLookup.Banner);
        foreach (var thread in threads)
        {
            var line = string.Join(Gap, scheme + Ref.Separator + thread.Id, MailText.Line(thread.Date), MailText.Line(thread.From), MailText.Line(thread.Subject));
            env.Out.WriteLine(line + ": " + MailText.Line(thread.Snippet));
        }

        return ExitCodes.Ok;
    }

    private static int FetchThread(BrainEnv env, string reference, Options options)
    {
        if (options.Get(LimitOption) is not null)
        {
            throw BrainException.Usage(Usage);
        }

        var connectors = Connectors.Load(env.Home);
        if (Ref.Parse(reference, connectors) is not ConnectorRef connectorRef)
        {
            var scheme = reference.Split(Ref.Separator)[0];
            throw new BrainException(GmailAccounts.Unknown(scheme, connectors));
        }

        if (connectorRef.Problem() is { } problem)
        {
            throw new BrainException(problem);
        }

        var account = GmailAccounts.AccountOf(connectorRef.Connector);
        var thread = GmailThreads.Fetch(Plugin(env), account, connectorRef.Id);
        env.Out.WriteLine(MailLookup.Banner);
        env.Out.WriteLine(connectorRef.Connector.Scheme + Ref.Separator + MailText.Line(thread.Id));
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

    /// <summary>Prints the thread's line, classifying and storing it first when it is new or changed; false when it failed.</summary>
    private static bool SyncOne(BrainEnv env, MailStore store, string account, MailThread thread)
    {
        var reference = GmailAccounts.Scheme(account) + Ref.Separator + thread.Id;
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
