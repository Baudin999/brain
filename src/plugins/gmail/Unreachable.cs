namespace Brain.Gmail;

/// <summary>Sends to Google, and tells a Google that cannot be reached, offline, unknown to DNS or timed out, as a <see cref="GmailException"/>.</summary>
internal static class Unreachable
{
    /// <summary>Runs <paramref name="send"/>; when it cannot reach <paramref name="what"/>, throws a failure that names it and why.</summary>
    public static async Task<HttpResponseMessage> Told(string what, Func<Task<HttpResponseMessage>> send, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(send);
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (HttpRequestException failed)
        {
            throw new GmailException($"could not reach {what}: {failed.Message}", failed);
        }
        catch (TaskCanceledException timedOut) when (!cancel.IsCancellationRequested)
        {
            throw new GmailException($"could not reach {what}: it did not answer in time", timedOut);
        }
    }
}
