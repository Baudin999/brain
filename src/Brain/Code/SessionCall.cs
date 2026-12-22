using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Brain.Serving;
using Brain.Windows;

namespace Brain.Code;

/// <summary>
/// A call that a command an agent runs in a brain code session, <c>brain ask</c> or <c>brain execute</c>, makes with the
/// key to the server of its project's window, which it waits on as long as the server takes.
/// </summary>
internal static class SessionCall
{
    /// <summary>
    /// Posts <paramref name="body"/> to <paramref name="path"/> of the server of <paramref name="project"/>'s brain code
    /// window and gives its word; refused when no server runs, which <paramref name="nobody"/> says, when it refuses, and
    /// when it went away first.
    /// </summary>
    public static TOut Post<TIn, TOut>(BrainEnv env, string project, string path, TIn body, JsonTypeInfo<TIn> sent, JsonTypeInfo<TOut> answered, string nobody)
    {
        var files = CodeProjectFiles.Of(env.Home, project);
        using var running = WindowClient.Running(files, CodeServer.App, project);
        if (running is null)
        {
            throw new BrainException(nobody);
        }

        // A body with its length: the server reads a body only by its Content-Length, which a streamed JsonContent leaves out.
        var json = JsonSerializer.Serialize(body, sent);
        using var waiting = new HttpClient { BaseAddress = running.BaseAddress, Timeout = Timeout.InfiniteTimeSpan };
        using var request = WindowClient.Keyed(HttpMethod.Post, path, files);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        try
        {
            using var response = waiting.Send(request);
            return Answer(response, answered);
        }
        catch (HttpRequestException gone)
        {
            throw new BrainException($"brain code's server went away before it answered: {gone.Message}");
        }
    }

    /// <summary>The server's word; its refusal is the command's.</summary>
    private static TOut Answer<TOut>(HttpResponseMessage response, JsonTypeInfo<TOut> answered)
    {
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var problem = response.Content.ReadFromJsonAsync(ReviewJson.Default.Problem).GetAwaiter().GetResult();
            throw new BrainException(problem?.Error ?? "brain code's server refused the call");
        }

        response.EnsureSuccessStatusCode();
        var answer = response.Content.ReadFromJsonAsync(answered).GetAwaiter().GetResult();
        return answer ?? throw BrainException.Failed("brain code's server said nothing of the call");
    }
}
