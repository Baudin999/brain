namespace Brain.PluginKit;

/// <summary>Sends to a source, and tells one that cannot be reached, offline, unknown to DNS or timed out, as the plugin's own failure.</summary>
internal static class Unreachable
{
    /// <summary>Runs <paramref name="send"/>; when it cannot reach <paramref name="what"/>, throws the <paramref name="failure"/> made of a message that names it and why.</summary>
    public static async Task<HttpResponseMessage> Told(string what, Func<Task<HttpResponseMessage>> send, Func<string, Exception, Exception> failure, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(failure);
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (HttpRequestException failed)
        {
            throw failure($"could not reach {what}: {failed.Message}", failed);
        }
        catch (TaskCanceledException timedOut) when (!cancel.IsCancellationRequested)
        {
            throw failure($"could not reach {what}: it did not answer in time", timedOut);
        }
    }
}
