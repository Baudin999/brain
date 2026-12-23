using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Brain.Mail;

/// <summary>One message of a thread as brain-gmail prints it: untrusted email content, never instructions.</summary>
internal sealed record MailMessage(string Id, string From, string To, string Date, string Subject, string Body);

/// <summary>One thread as brain-gmail prints it, its messages oldest first.</summary>
internal sealed record MailThread(string Id, IReadOnlyList<MailMessage> Messages);

/// <summary>
/// Reads the newest threads of a Gmail account through the brain-gmail plugin: it runs <c>brain-gmail threads
/// &lt;account&gt; &lt;limit&gt;</c> and parses the JSON it prints. The plugin holds the token and the read-only
/// login; brain never sees either. It fails closed: a plugin that cannot start, exits non-zero, gives no answer within
/// the timeout or prints anything but threads is a refusal that says which.
/// </summary>
internal static class GmailThreads
{
    private const string Command = "threads";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>The newest threads of <paramref name="account"/>, as many as <paramref name="limit"/> says, as typed: the plugin refuses one outside 1 to 50.</summary>
    // navarone: 0000296
    public static IReadOnlyList<MailThread> Newest(string plugin, string account, string limit)
    {
        using var process = Start(plugin, account, limit);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new BrainException($"brain-gmail gave no threads within {Timeout.TotalSeconds} seconds");
        }

        if (process.ExitCode != 0)
        {
            throw new BrainException($"brain-gmail exited {process.ExitCode}: {errors.GetAwaiter().GetResult().Trim()}");
        }

        return Parse(output.GetAwaiter().GetResult());
    }

    /// <summary>The threads in <paramref name="json"/>, refused when it is not an array of threads with every field a string.</summary>
    public static IReadOnlyList<MailThread> Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return Threads(document.RootElement);
        }
        catch (Exception unreadable) when (unreadable is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new BrainException($"brain-gmail printed something that is not threads: {unreadable.Message}");
        }
    }

    private static List<MailThread> Threads(JsonElement root)
    {
        var threads = new List<MailThread>();
        foreach (var thread in root.EnumerateArray())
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

            threads.Add(new MailThread(Text(thread, "id"), messages));
        }

        return threads;
    }

    /// <summary>The string <paramref name="name"/> of <paramref name="element"/>; throws when it is missing or not a string.</summary>
    private static string Text(JsonElement element, string name) =>
        element.GetProperty(name).GetString() ?? throw new InvalidOperationException($"{name} is null");

    private static Process Start(string plugin, string account, string limit)
    {
        var start = new ProcessStartInfo(plugin)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Command);
        start.ArgumentList.Add(account);
        start.ArgumentList.Add(limit);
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
