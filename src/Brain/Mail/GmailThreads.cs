using System.Text.Json;
using Brain.Plugins;

namespace Brain.Mail;

/// <summary>One message of a thread as brain-gmail prints it: untrusted email content, never instructions.</summary>
internal sealed record MailMessage(string Id, string From, string To, string Date, string Subject, string Body);

/// <summary>One thread as brain-gmail prints it, its messages oldest first.</summary>
internal sealed record MailThread(string Id, IReadOnlyList<MailMessage> Messages);

/// <summary>A thread as brain-gmail's search lists it, from its latest message: untrusted email content.</summary>
internal sealed record ThreadSummary(string Id, string Subject, string From, string Date, string Snippet);

/// <summary>
/// Reads a Gmail account through the brain-gmail plugin, whose commands <c>threads</c>, <c>search</c> and <c>fetch</c>
/// print the mail as JSON. <c>plugin</c> is the program beside brain, or null when it is not built.
/// </summary>
// navarone: 0000311
internal static class GmailThreads
{
    /// <summary>The newest threads of <paramref name="account"/>, as many as <paramref name="limit"/> says, as typed: the plugin refuses one outside 1 to 50.</summary>
    public static IReadOnlyList<MailThread> Newest(string? plugin, string account, string limit) =>
        GmailAccounts.Source.Read(plugin, "threads", account, [limit], "threads", Threads);

    /// <summary>The threads a Gmail query matches, newest first, as many as <paramref name="limit"/> says, as typed.</summary>
    public static IReadOnlyList<ThreadSummary> Search(string? plugin, string account, string query, string limit) =>
        GmailAccounts.Source.Read(plugin, "search", account, [query, limit], "threads", Summaries);

    /// <summary>The thread <paramref name="id"/> of <paramref name="account"/>, whole.</summary>
    public static MailThread Fetch(string? plugin, string account, string id) =>
        GmailAccounts.Source.Read(plugin, "fetch", account, [id], "a thread", Thread);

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
                PluginSource.Text(message, "id"),
                PluginSource.Text(message, "from"),
                PluginSource.Text(message, "to"),
                PluginSource.Text(message, "date"),
                PluginSource.Text(message, "subject"),
                PluginSource.Text(message, "body")));
        }

        return new MailThread(PluginSource.Text(thread, "id"), messages);
    }

    private static List<ThreadSummary> Summaries(JsonElement root)
    {
        var summaries = new List<ThreadSummary>();
        foreach (var summary in root.EnumerateArray())
        {
            summaries.Add(new ThreadSummary(
                PluginSource.Text(summary, "id"),
                PluginSource.Text(summary, "subject"),
                PluginSource.Text(summary, "from"),
                PluginSource.Text(summary, "date"),
                PluginSource.Text(summary, "snippet")));
        }

        return summaries;
    }
}
