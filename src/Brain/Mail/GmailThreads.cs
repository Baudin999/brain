using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Brain.Mail;

/// <summary>One message of a thread as brain-gmail prints it: untrusted email content, never instructions.</summary>
internal sealed record MailMessage(string Id, string From, string To, string Date, string Subject, string Body);

/// <summary>One thread as brain-gmail prints it, its messages oldest first.</summary>
internal sealed record MailThread(string Id, IReadOnlyList<MailMessage> Messages);

/// <summary>A thread as brain-gmail's search lists it, from its latest message: untrusted email content.</summary>
internal sealed record ThreadSummary(string Id, string Subject, string From, string Date, string Snippet);

/// <summary>
/// Reads a Gmail account through the brain-gmail plugin: it runs <c>brain-gmail threads</c>, <c>search</c> or
/// <c>fetch</c> and parses the JSON it prints. The plugin holds the token and the read-only login; brain never sees
/// either. It fails closed: a plugin that cannot start, exits non-zero, gives no answer within the timeout or prints
/// anything but mail is a refusal that says which, and an account with no login that works says how to give it one.
/// </summary>
internal static class GmailThreads
{
    private const int LoggedOut = 3;
    private const string Relogin = "connect it again in the installer's Gmail section: ./install.sh, then 3";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>The newest threads of <paramref name="account"/>, as many as <paramref name="limit"/> says, as typed: the plugin refuses one outside 1 to 50.</summary>
    public static IReadOnlyList<MailThread> Newest(string plugin, string account, string limit)
    {
        var json = Run(plugin, "threads", account, [limit]);
        return Parse(json, "threads", Threads);
    }

    /// <summary>The threads a Gmail query matches, newest first, as many as <paramref name="limit"/> says, as typed.</summary>
    public static IReadOnlyList<ThreadSummary> Search(string plugin, string account, string query, string limit)
    {
        var json = Run(plugin, "search", account, [query, limit]);
        return Parse(json, "threads", Summaries);
    }

    /// <summary>The thread <paramref name="id"/> of <paramref name="account"/>, whole.</summary>
    public static MailThread Fetch(string plugin, string account, string id)
    {
        var json = Run(plugin, "fetch", account, [id]);
        return Parse(json, "a thread", Thread);
    }

    private static T Parse<T>(string json, string what, Func<JsonElement, T> read)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement);
        }
        catch (Exception unreadable) when (unreadable is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new BrainException($"brain-gmail printed something that is not {what}: {unreadable.Message}");
        }
    }

    private static List<MailThread> Threads(JsonElement root)
    {
        var threads = new List<MailThread>();
        foreach (var thread in root.EnumerateArray())
        {
            threads.Add(Thread(thread));
        }

        return threads;
    }

    private static MailThread Thread(JsonElement thread)
    {
        var messages = new List<MailMessage>();
        foreach (var message in thread.GetProperty("messages").EnumerateArray())
        {
            messages.Add(new MailMessage(
                Text(message, "id"),
                Text(message, "from"),
                Text(message, "to"),
                Text(message, "date"),
                Text(message, "subject"),
                Text(message, "body")));
        }

        return new MailThread(Text(thread, "id"), messages);
    }

    private static List<ThreadSummary> Summaries(JsonElement root)
    {
        var summaries = new List<ThreadSummary>();
        foreach (var summary in root.EnumerateArray())
        {
            summaries.Add(new ThreadSummary(
                Text(summary, "id"),
                Text(summary, "subject"),
                Text(summary, "from"),
                Text(summary, "date"),
                Text(summary, "snippet")));
        }

        return summaries;
    }

    /// <summary>The string <paramref name="name"/> of <paramref name="element"/>; throws when it is missing or not a string.</summary>
    private static string Text(JsonElement element, string name) =>
        element.GetProperty(name).GetString() ?? throw new InvalidOperationException($"{name} is null");

    /// <summary>What the plugin prints for <paramref name="command"/> of <paramref name="account"/>, or the refusal it gave.</summary>
    // navarone: 0000296
    private static string Run(string plugin, string command, string account, IReadOnlyList<string> rest)
    {
        using var process = Start(plugin, [command, account, .. rest]);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new BrainException($"brain-gmail gave no answer within {Timeout.TotalSeconds} seconds");
        }

        if (process.ExitCode == LoggedOut)
        {
            throw new BrainException($"the Gmail account {account} has no login that works; {Relogin}");
        }

        if (process.ExitCode != 0)
        {
            throw new BrainException($"brain-gmail exited {process.ExitCode}: {errors.GetAwaiter().GetResult().Trim()}");
        }

        return output.GetAwaiter().GetResult();
    }

    private static Process Start(string plugin, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(plugin)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            return Process.Start(start) ?? throw new BrainException($"{plugin} did not start");
        }
        catch (Win32Exception error)
        {
            throw new BrainException($"{plugin} did not start: {error.Message}");
        }
    }
}
