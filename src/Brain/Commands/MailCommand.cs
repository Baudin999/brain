using Brain.Mail;

namespace Brain.Commands;

/// <summary>
/// <c>brain mail sync &lt;account&gt; [--limit N]</c>: reads the newest threads of a Gmail account through the
/// brain-gmail plugin, and classifies and summarises each thread that is new or has a new latest message since it was
/// stored, in the mail store. Each thread prints one line. A thread the model cannot classify is told as failed and not
/// stored, and the sync goes on with the rest; any failure makes the exit 1. It writes no node. The plugin refuses an
/// account that is not lowercase-hyphenated and a limit outside 1 to 50, so the rules live in one place.
/// </summary>
internal static class MailCommand
{
    public const string Name = "mail";
    public const string DefaultLimit = "20";

    private const string Sync = "sync";
    private const string LimitOption = "limit";
    private static readonly string Usage = Help.UsageOf(Name);

    // navarone: 0000294
    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        var options = Options.Parse(arguments, LimitOption);
        if (options.Positional is not [Sync, var account])
        {
            throw BrainException.Usage(Usage);
        }

        var limit = options.Get(LimitOption) ?? DefaultLimit;
        if (env.Gmail is null)
        {
            throw new BrainException("brain-gmail is not built beside brain; ./install.sh builds it when it connects a Gmail account");
        }

        var threads = GmailThreads.Newest(env.Gmail, account, limit);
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
