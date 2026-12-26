namespace Brain.PluginKit;

/// <summary>How a plugin reaches its source: the one client it sends with, and what it says when the source cannot be reached.</summary>
internal static class PluginHttp
{
    /// <summary>A client over <paramref name="source"/>, which the caller keeps, or over the network when there is none.</summary>
    public static HttpClient Client(HttpMessageHandler? source)
    {
        if (source is null)
        {
            return new HttpClient();
        }

        return new HttpClient(source, disposeHandler: false);
    }

    /// <summary>
    /// Runs <paramref name="send"/>; when it cannot reach <paramref name="what"/>, offline, unknown to DNS or timed out,
    /// throws a failure that names it and why.
    /// </summary>
    public static async Task<HttpResponseMessage> Reach(string what, Func<Task<HttpResponseMessage>> send, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(send);
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (HttpRequestException failed)
        {
            throw new PluginException($"could not reach {what}: {failed.Message}", failed);
        }
        catch (TaskCanceledException timedOut) when (!cancel.IsCancellationRequested)
        {
            throw new PluginException($"could not reach {what}: it did not answer in time", timedOut);
        }
    }
}
