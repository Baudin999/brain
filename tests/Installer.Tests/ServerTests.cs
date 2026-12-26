using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Brain.Gmail;
using Brain.Serving;

namespace BrainInstaller.Tests;

/// <summary>
/// The installer's window server on a free port of 127.0.0.1: the page and its sheet come from the installer beside
/// brain's shared stylebook, the window reads everything from one query and changes the install through one call.
/// The test plays the window: it trades the launch code the server opened its window with.
/// </summary>
public sealed class ServerTests : IDisposable
{
    private readonly TempMachine temp = new();
    private readonly FakeMachine machine = new();
    private readonly HttpClient http = new();
    private readonly CancellationTokenSource stop = new();
    private string? launched;

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
        http.Dispose();
        machine.Dispose();
        temp.Dispose();
    }

    [Fact]
    public async Task TheWindowReadsOneQueryAndChangesTheInstallOnlyThroughACommand()
    {
        var (server, serving) = Start();
        var origin = server.Origin;
        var session = await Trade(origin).ConfigureAwait(true);

        var page = await http.GetStringAsync(new Uri(origin + "/")).ConfigureAwait(true);
        var sheet = await http.GetStringAsync(new Uri(origin + "/installer.css")).ConfigureAwait(true);
        var tokens = await http.GetStringAsync(new Uri(origin + "/tokens.css")).ConfigureAwait(true);
        var state = JsonNode.Parse(await Call(origin, session, HttpMethod.Get, "/api/state").ConfigureAwait(true))!;
        using var unsigned = await Send(origin, session, "/api/command", """{"name":"choose","args":{"field":"mode","value":"plan"}}""", withOrigin: false).ConfigureAwait(true);
        using var refused = await Send(origin, session, "/api/command", """{"name":"choose","args":{"field":"mode","value":"yolo"}}""").ConfigureAwait(true);
        using var chosen = await Send(origin, session, "/api/command", """{"name":"choose","args":{"field":"mode","value":"plan"}}""").ConfigureAwait(true);
        var after = JsonNode.Parse(await Call(origin, session, HttpMethod.Get, "/api/state").ConfigureAwait(true))!;
        using var stranger = await http.GetAsync(new Uri(origin + "/api/state")).ConfigureAwait(true);

        Assert.Contains("/installer.js", page, StringComparison.Ordinal);
        Assert.Contains(".installer-section", sheet, StringComparison.Ordinal);
        Assert.Contains("--ink:", tokens, StringComparison.Ordinal);
        Assert.Equal("default", state["settings"]!["choices"]!["mode"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, unsigned.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("yolo is no permission mode", await refused.Content.ReadAsStringAsync().ConfigureAwait(true), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, chosen.StatusCode);
        Assert.Equal("plan", after["settings"]!["choices"]!["mode"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        await stop.CancelAsync().ConfigureAwait(true);
        await serving.ConfigureAwait(true);
    }

    private (InstallerServer Server, Task Serving) Start()
    {
        var state = Path.Combine(temp.Root, "state");
        var server = new InstallerServer(state, temp.Checkout, TextWriter.Null, Opened, TimeProvider.System, new OmarchyTheme(temp.Root, colorCommand: null));
        var gmail = new GmailConnections(new AccountStore(temp.Tokens, temp.FormerTokens), http, TimeProvider.System, machine, server.Changed);
        var options = new InstallerOptions(temp.Choices, Publish: false, new InstallChoices { Data = temp.Data });
        server.Setup = new Setup(temp.At, temp.Root, temp.Checkout, new ChoicesFile(temp.Choices), options, machine, gmail, TimeProvider.System, server.Changed);
        var serving = server.Serve(stop.Token);
        SpinWait.SpinUntil(() => launched is not null, TimeSpan.FromSeconds(10));
        return (server, serving);
    }

    /// <summary>The launch file the server opened its window on: it names the page with the launch code in its fragment.</summary>
    private bool Opened(string url)
    {
        launched = File.ReadAllText(new Uri(url).LocalPath);
        return true;
    }

    private async Task<string> Trade(string origin)
    {
        var at = launched!.IndexOf("#launch=", StringComparison.Ordinal) + "#launch=".Length;
        var code = launched.Substring(at, 64);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(origin + "/api/launch")) { Content = JsonContent.Create(new { code }) };
        request.Headers.Add("Origin", origin);
        using var response = await http.SendAsync(request).ConfigureAwait(true);
        var session = JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(true))!;
        return session["token"]!.GetValue<string>();
    }

    private async Task<string> Call(string origin, string session, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, new Uri(origin + path));
        request.Headers.Add("X-Window-Session", session);
        using var response = await http.SendAsync(request).ConfigureAwait(true);
        return await response.Content.ReadAsStringAsync().ConfigureAwait(true);
    }

    private async Task<HttpResponseMessage> Send(string origin, string session, string path, string body, bool withOrigin = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(origin + path)) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Window-Session", session);
        if (withOrigin)
        {
            request.Headers.Add("Origin", origin);
        }

        return await http.SendAsync(request).ConfigureAwait(true);
    }
}
