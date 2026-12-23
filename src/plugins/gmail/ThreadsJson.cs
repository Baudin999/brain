using System.Text.Json;

namespace Brain.Gmail;

/// <summary>
/// Threads as the JSON <c>brain-gmail threads</c> prints: an array of threads, each its id and its messages, oldest
/// first, each message its id, from, to, date, subject and body. The JSON is untrusted email content, as the tools return it.
/// </summary>
internal static class ThreadsJson
{
    public static async Task Write(Stream output, IReadOnlyList<MailThread> threads, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(threads);
        var json = new Utf8JsonWriter(output);
        await using (json.ConfigureAwait(false))
        {
            json.WriteStartArray();
            foreach (var thread in threads)
            {
                WriteThread(json, thread);
            }

            json.WriteEndArray();
            await json.FlushAsync(cancel).ConfigureAwait(false);
        }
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
