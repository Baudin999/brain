using System.Text.Json;

namespace Brain.Gmail;

/// <summary>
/// Mail as the JSON brain-gmail's reads print. <c>threads</c> prints an array of threads, each its id and its messages,
/// oldest first, each message its id, from, to, date, subject and body; <c>fetch</c> prints one such thread; and
/// <c>search</c> an array of summaries, each its id, subject, from, date and snippet. The JSON is untrusted email
/// content, as the tools return it.
/// </summary>
internal static class ThreadsJson
{
    public static Task Write(Stream output, IReadOnlyList<MailThread> threads, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(threads);
        return Written(output, json => WriteThreads(json, threads), cancel);
    }

    public static Task WriteOne(Stream output, MailThread thread, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(thread);
        return Written(output, json => WriteThread(json, thread), cancel);
    }

    public static Task WriteSummaries(Stream output, IReadOnlyList<ThreadSummary> summaries, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        return Written(output, json => WriteSummaries(json, summaries), cancel);
    }

    private static async Task Written(Stream output, Action<Utf8JsonWriter> write, CancellationToken cancel)
    {
        var json = new Utf8JsonWriter(output);
        await using (json.ConfigureAwait(false))
        {
            write(json);
            await json.FlushAsync(cancel).ConfigureAwait(false);
        }
    }

    private static void WriteThreads(Utf8JsonWriter json, IReadOnlyList<MailThread> threads)
    {
        json.WriteStartArray();
        foreach (var thread in threads)
        {
            WriteThread(json, thread);
        }

        json.WriteEndArray();
    }

    private static void WriteSummaries(Utf8JsonWriter json, IReadOnlyList<ThreadSummary> summaries)
    {
        json.WriteStartArray();
        foreach (var summary in summaries)
        {
            json.WriteStartObject();
            json.WriteString("id", summary.Id);
            json.WriteString("subject", summary.Subject);
            json.WriteString("from", summary.From);
            json.WriteString("date", summary.Date);
            json.WriteString("snippet", summary.Snippet);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteThread(Utf8JsonWriter json, MailThread thread)
    {
        json.WriteStartObject();
        json.WriteString("id", thread.Id);
        json.WriteStartArray("messages");
        foreach (var message in thread.Messages)
        {
            json.WriteStartObject();
            json.WriteString("id", message.Id);
            json.WriteString("from", message.From);
            json.WriteString("to", message.To);
            json.WriteString("date", message.Date);
            json.WriteString("subject", message.Subject);
            json.WriteString("body", message.Body);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }
}
