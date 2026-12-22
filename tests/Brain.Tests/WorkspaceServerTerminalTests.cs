using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Brain.Windows;

namespace Brain.Tests;

/// <summary>
/// The project's terminals: a login shell on a real terminal in the project's folder, which the window types into,
/// resizes and listens to, and closes; and no page but the workspace's own reaches one.
/// </summary>
public sealed partial class WorkspaceServerTests
{
    /// <summary>A shell starts in the project's folder, runs what is typed, takes its size, and its stream says once it ended.</summary>
    [Fact]
    public async Task ATerminalRunsALoginShellInTheProjectThatTheWindowTypesInto()
    {
        var token = await Trade(Code(await Launch()));
        var id = await OpenTerminal(token, 80, 24);
        using var stream = await TerminalOutput(token, id);
        using var output = new StreamReader(await stream.Content.ReadAsStreamAsync());

        await Type(token, id, "echo \"at $(pwd) $((6*7))\"; stty size\n");
        var said = await Until(output, "rows", (text) => text.Contains("24 80", StringComparison.Ordinal));
        var resized = await Send(HttpMethod.Post, "/api/terminal/size", Json(new { id, columns = 100, rows = 30 }), token: token, origin: server.Origin);
        await Type(token, id, "stty size\n");
        var after = await Until(output, "the new size", (text) => text.Contains("30 100", StringComparison.Ordinal));
        var closed = await Send(HttpMethod.Post, "/api/terminal/close", Json(new { id }), token: token, origin: server.Origin);
        var ended = await Until(output, "ended", (_) => false);

        Assert.Contains("at " + project + " 42", said, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, resized.StatusCode);
        Assert.Contains("30 100", after, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        Assert.NotNull(ended);
    }

    /// <summary>
    /// Each open is a new terminal, and one that listens late hears what came before, so two windows of the project
    /// share a terminal.
    /// </summary>
    [Fact]
    public async Task EachOpenIsANewTerminalAndALateListenerHearsWhatCameBefore()
    {
        var token = await Trade(Code(await Launch()));
        var first = await OpenTerminal(token, 80, 24);
        var second = await OpenTerminal(token, 80, 24);
        await Type(token, first, "echo \"first $((2+3))\"\n");
        using (var early = await TerminalOutput(token, first))
        {
            using var reader = new StreamReader(await early.Content.ReadAsStreamAsync());
            await Until(reader, "the first's output", (text) => text.Contains("first 5", StringComparison.Ordinal));
        }

        using var late = await TerminalOutput(token, first);
        using var output = new StreamReader(await late.Content.ReadAsStreamAsync());
        var heard = await Until(output, "what came before", (text) => text.Contains("first 5", StringComparison.Ordinal));

        Assert.NotEqual(first, second);
        Assert.Contains("first 5", heard, StringComparison.Ordinal);
        await Send(HttpMethod.Post, "/api/terminal/close", Json(new { id = first }), token: token, origin: server.Origin);
        await Send(HttpMethod.Post, "/api/terminal/close", Json(new { id = second }), token: token, origin: server.Origin);
    }

    /// <summary>
    /// A terminal runs a shell, so only the workspace's own page reaches one: without the page's session nothing is
    /// answered, a POST from another origin is refused, a call the browser says comes from another page is refused,
    /// even with the session, and a POST that names no origin is no call. None of them starts a shell.
    /// </summary>
    [Fact]
    public async Task APageFromAnotherOriginReachesNoTerminal()
    {
        var token = await Trade(Code(await Launch()));
        var size = Json(new { columns = 80, rows = 24 });

        var sessionless = await Send(HttpMethod.Post, "/api/terminal/open", size, origin: server.Origin);
        var elsewhere = await Send(HttpMethod.Post, "/api/terminal/open", size, token: token, origin: "http://evil.example");
        var framer = await Send(HttpMethod.Post, "/api/terminal/open", size, token: token, origin: Frame);
        var crossSite = await SendFrom("cross-site", HttpMethod.Post, "/api/terminal/open", size, token);
        var sameSite = await SendFrom("same-site", HttpMethod.Get, "/api/terminal/output?id=1", null, token);
        var unnamed = await Send(HttpMethod.Post, "/api/terminal/open", size, token: token);
        var preflight = await Send(HttpMethod.Options, "/api/terminal/open", origin: "http://evil.example");
        var own = await SendFrom("same-origin", HttpMethod.Post, "/api/terminal/open", size, token);

        Assert.Equal(HttpStatusCode.Unauthorized, sessionless.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, framer.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, crossSite.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, sameSite.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unnamed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, preflight.StatusCode);
        Assert.False(preflight.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        using var opened = await Json(own);
        Assert.Equal("1", opened.RootElement.GetProperty("id").GetString());
        await Send(HttpMethod.Post, "/api/terminal/close", Json(new { id = "1" }), token: token, origin: server.Origin);
    }

    /// <summary>
    /// A terminal opened with commands runs them one at a time and stops at the first that fails; its stream says the
    /// command the chain ended on, its exit code and the last of its output, and the shell stays open in the folder the
    /// commands left.
    /// </summary>
    [Fact]
    public async Task ATerminalOpenedWithCommandsRunsThemUntilOneFailsAndLeavesItsShell()
    {
        var token = await Trade(Code(await Launch()));
        var id = await OpenTerminal(token, 80, 24, ["cd src", "echo \"made $((6*7))\"; false", "touch never"]);
        using var stream = await TerminalOutput(token, id);
        using var output = new StreamReader(await stream.Content.ReadAsStreamAsync());

        using var chain = await Chained(output);
        await Type(token, id, "echo \"now in $(pwd)\"\n");
        var after = await Until(output, "the shell after the chain", (text) => text.Contains("now in " + Path.Combine(project, "src"), StringComparison.Ordinal));

        Assert.Equal(2, chain.RootElement.GetProperty("at").GetInt32());
        Assert.Equal(1, chain.RootElement.GetProperty("exit").GetInt32());
        Assert.Equal("made 42", chain.RootElement.GetProperty("tail").GetString());
        Assert.Contains("now in", after, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(project, "src", "never")));
        await Send(HttpMethod.Post, "/api/terminal/close", Json(new { id }), token: token, origin: server.Origin);
    }

    /// <summary>
    /// Commands reach a terminal only from the workspace's own page: an open with commands from another origin, or one
    /// the browser marks as from another page, is refused and runs nothing.
    /// </summary>
    [Fact]
    public async Task AForgedOpenWithCommandsFromAnotherOriginRunsNothing()
    {
        var token = await Trade(Code(await Launch()));
        var forged = Json(new { columns = 80, rows = 24, commands = ForgedCommands });

        var elsewhere = await Send(HttpMethod.Post, "/api/terminal/open", forged, token: token, origin: "http://evil.example");
        var framer = await Send(HttpMethod.Post, "/api/terminal/open", forged, token: token, origin: Frame);
        var crossSite = await SendFrom("cross-site", HttpMethod.Post, "/api/terminal/open", forged, token);
        var sessionless = await Send(HttpMethod.Post, "/api/terminal/open", forged, origin: server.Origin);
        await Task.Delay(500);

        Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, framer.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, crossSite.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionless.StatusCode);
        Assert.False(File.Exists(Path.Combine(project, "forged")));
    }

    [Fact]
    public async Task ATerminalThatIsNotOpenIsRefused()
    {
        var token = await Trade(Code(await Launch()));

        var typed = await Send(HttpMethod.Post, "/api/terminal/input", Json(new { id = "9", data = "ls\n" }), token: token, origin: server.Origin);
        var heard = await Send(HttpMethod.Get, "/api/terminal/output?id=9", token: token);
        var closed = await Send(HttpMethod.Post, "/api/terminal/close", Json(new { id = "9" }), token: token, origin: server.Origin);
        var huge = await Send(HttpMethod.Post, "/api/terminal/open", Json(new { columns = 0, rows = 24 }), token: token, origin: server.Origin);

        Assert.Equal(HttpStatusCode.NotFound, typed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, heard.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, huge.StatusCode);
    }

    /// <summary>
    /// t opens a terminal as a tab that takes the keys, and what is typed runs in its shell; Alt+Escape leaves it for the
    /// tree, Tab goes back in, Alt+] and [ step the tabs with its scrollback kept, and closing its tab lets its xterm go.
    /// </summary>
    [WindowFact]
    public async Task TheWindowOpensATerminalAsATabThatTakesTheKeys()
    {
        var window = await Headless.Open(await Launch().ConfigureAwait(false), Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("document.querySelectorAll('.row.tree').length > 0", "true").ConfigureAwait(false);
            await window.Until("unkeyed().length", "0").ConfigureAwait(false);
            await window.Eval("execute('file.open', { path: 'README.md' })").ConfigureAwait(false);
            await window.Press("t", "KeyT").ConfigureAwait(false);
            await window.Until("workspace.current?.kind + ' ' + workspace.focus", "terminal terminal").ConfigureAwait(false);
            await window.Until("[...document.querySelectorAll('.tabs .tab')].map((tab) => tab.textContent).join()", "README.md,terminal 1").ConfigureAwait(false);
            await window.Until("document.activeElement?.closest('#terminal') !== null", "true").ConfigureAwait(false);

            await window.Type("echo \"brain $((6*7))\"").ConfigureAwait(false);
            await window.Press("Enter", "Enter", "\r").ConfigureAwait(false);
            await window.Until(Screen + ".includes('brain 42')", "true").ConfigureAwait(false);

            await window.Press("Escape", "Escape", modifiers: 1).ConfigureAwait(false);
            await window.Until("workspace.focus", "tree").ConfigureAwait(false);
            await window.Press("Tab", "Tab").ConfigureAwait(false);
            await window.Until("workspace.focus", "terminal").ConfigureAwait(false);
            await window.Press("[", "BracketLeft", modifiers: 1).ConfigureAwait(false);
            await window.Until("workspace.current.path + ' ' + workspace.focus", "README.md reader").ConfigureAwait(false);
            await window.Press("]", "BracketRight").ConfigureAwait(false);
            await window.Until("workspace.current.path + ' ' + workspace.focus", "terminal:1 terminal").ConfigureAwait(false);
            await window.Until(Screen + ".includes('brain 42') + ' ' + terminalViews.size", "true 1").ConfigureAwait(false);

            await window.Press("Escape", "Escape", modifiers: 1).ConfigureAwait(false);
            await window.Press("x", "KeyX").ConfigureAwait(false);
            await window.Until("workspace.buffers.length + ' ' + terminalViews.size", "1 0").ConfigureAwait(false);
            Assert.Empty(window.Exceptions);
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The workspace executes a host's command only from the window that frames it: a message that comes from any other
    /// window, here the page's own with no frame around it, opens no terminal and runs nothing.
    /// </summary>
    [WindowFact]
    public async Task AMessageFromAWindowThatDoesNotFrameTheWorkspaceRunsNothing()
    {
        var window = await Headless.Open(await Launch().ConfigureAwait(false), Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("document.querySelectorAll('.row.tree').length > 0", "true").ConfigureAwait(false);
            await window.Eval("window.postMessage({ command: 'terminal.open', args: { commands: ['touch forged'] } }, '*')").ConfigureAwait(false);
            await Task.Delay(500).ConfigureAwait(false);

            await window.Until("workspace.buffers.length + ' ' + workspace.records.filter((one) => one.source === 'host').length", "0 0").ConfigureAwait(false);
            Assert.False(File.Exists(Path.Combine(project, "forged")));
            Assert.Empty(window.Exceptions);
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A terminal of the host's commands tells the host how they ended, and closing its tab before they ended tells the
    /// host the run stopped, and nothing of the shell's end after it; a tab closed after they ended tells it nothing more.
    /// </summary>
    [WindowFact]
    public async Task ATerminalOfTheHostsCommandsTellsTheHostHowTheyEndedOrThatItsTabClosedFirst()
    {
        var window = await Headless.Open(await Launch().ConfigureAwait(false), Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("document.querySelectorAll('.row.tree').length > 0", "true").ConfigureAwait(false);
            await window.Eval("window.told = []; tellHost = (said) => told.push(said.workspace + ' ' + said.run + ' ' + (said.exit ?? ''))").ConfigureAwait(false);

            await window.Eval("execute('terminal.open', { commands: ['false'], ran: { session: 's', execute: 'commands-1', run: 1 } })").ConfigureAwait(false);
            await window.Until("told.join()", "ran 1 1").ConfigureAwait(false);
            await window.Eval("execute('buffer.close', {})").ConfigureAwait(false);
            await window.Until("workspace.buffers.length", "0").ConfigureAwait(false);

            await window.Eval("execute('terminal.open', { commands: ['sleep 60'], ran: { session: 's', execute: 'commands-1', run: 2 } })").ConfigureAwait(false);
            await window.Until("terminalViews.size", "1").ConfigureAwait(false);
            await window.Eval("execute('buffer.close', {})").ConfigureAwait(false);
            await window.Until("workspace.buffers.length", "0").ConfigureAwait(false);
            await Task.Delay(500).ConfigureAwait(false);

            await window.Until("told.join()", "ran 1 1,stopped 2 ").ConfigureAwait(false);
            Assert.Empty(window.Exceptions);
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>What a forged open would run, were it let: a file it leaves behind.</summary>
    private static readonly string[] ForgedCommands = ["touch forged"];

    /// <summary>The text on the current terminal's screen and in its scrollback, as a script the window evaluates.</summary>
    private const string Screen =
        "(() => { const lines = terminalViews.get(workspace.current.id).term.buffer.active; let text = ''; "
        + "for (let at = 0; at < lines.length; at++) text += lines.getLine(at).translateToString(true) + '\\n'; return text; })()";

    /// <summary>xterm.js and its two addons come from brain itself, each the file its pinned release ships, under the page's policy.</summary>
    [Theory]
    [InlineData("/xterm.js", XtermSha256)]
    [InlineData("/xterm.css", XtermCssSha256)]
    [InlineData("/xterm-addon-fit.js", FitSha256)]
    [InlineData("/xterm-addon-webgl.js", WebglSha256)]
    public async Task XtermComesFromBrainItselfAtItsPinnedRelease(string path, string sha256)
    {
        var page = await (await Send(HttpMethod.Get, "/")).Content.ReadAsStringAsync();
        var file = await Send(HttpMethod.Get, path);

        Assert.Contains($"\"{path}\"", page, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(await file.Content.ReadAsByteArrayAsync())));
    }

    /// <summary>
    /// The SHA-256 of each vendored file of xterm.js: lib/xterm.js and css/xterm.css of @xterm/xterm 6.0.0's npm tarball,
    /// lib/addon-fit.js of @xterm/addon-fit 0.11.0's and lib/addon-webgl.js of @xterm/addon-webgl 0.19.0's, each tarball
    /// checked against the registry's sha512 integrity. Any change to a vendored file fails here, so a new release comes
    /// in only with these checked again.
    /// </summary>
    private const string XtermSha256 = "14903579ff54664cd72f8e8699e6961a6272c21863ec1c3b118cdc8af5d4a972";

    private const string XtermCssSha256 = "854a7c0fb70e8b1a083c16797ab827299fb18744f5ad34f227b48337e33293c6";
    private const string FitSha256 = "ba3ea256ce0620a0992a197d6c9baea64823fc93d8da07a9e366ca9943c18527";
    private const string WebglSha256 = "b85f8d4b3e9756bebb757e3fe47134d70f03ea3d6b187624426d2e2b65dec06c";

    private async Task<string> OpenTerminal(string token, int columns, int rows, string[]? commands = null)
    {
        var reply = await Send(HttpMethod.Post, "/api/terminal/open", Json(new { columns, rows, commands }), token: token, origin: server.Origin).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        using var json = await Json(reply).ConfigureAwait(false);
        return json.RootElement.GetProperty("id").GetString()!;
    }

    private async Task Type(string token, string id, string data)
    {
        var reply = await Send(HttpMethod.Post, "/api/terminal/input", Json(new { id, data }), token: token, origin: server.Origin).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, reply.StatusCode);
    }

    private async Task<HttpResponseMessage> TerminalOutput(string token, string id)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/terminal/output?id=" + id);
        request.Headers.Add(WindowServer.SessionHeader, token);
        var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        return reply;
    }

    /// <summary>A call a browser marks with where it comes from, as Sec-Fetch-Site says, and with the page's origin on a POST.</summary>
    private async Task<HttpResponseMessage> SendFrom(string site, HttpMethod method, string path, string? body, string token)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            request.Headers.Add("Origin", server.Origin);
        }

        request.Headers.Add(WindowServer.SessionHeader, token);
        request.Headers.Add("Sec-Fetch-Site", site);
        return await client.SendAsync(request).ConfigureAwait(false);
    }

    /// <summary>What the terminal's stream says of how its chain ended; it fails after a wait.</summary>
    private static async Task<JsonDocument> Chained(StreamReader output)
    {
        using var limit = new CancellationTokenSource(Wait);
        var named = string.Empty;
        while (await output.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                named = line["event: ".Length..];
            }

            if (named == "chain" && line.StartsWith("data: ", StringComparison.Ordinal))
            {
                return JsonDocument.Parse(line["data: ".Length..]);
            }
        }

        throw new InvalidOperationException("the terminal's stream ended before its chain did");
    }

    /// <summary>
    /// What the terminal said, decoded, once <paramref name="done"/> holds for it, or once its stream says the shell ended;
    /// it fails after a wait.
    /// </summary>
    private static async Task<string> Until(StreamReader output, string what, Func<string, bool> done)
    {
        using var limit = new CancellationTokenSource(Wait);
        var said = new StringBuilder();
        var named = string.Empty;
        while (await output.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                named = line["event: ".Length..];
            }

            if (named == "ended")
            {
                return said.ToString();
            }

            if (named == "output" && line.StartsWith("data: ", StringComparison.Ordinal))
            {
                said.Append(Encoding.UTF8.GetString(Convert.FromBase64String(line["data: ".Length..])));
                if (done(said.ToString()))
                {
                    return said.ToString();
                }
            }
        }

        throw new InvalidOperationException("the terminal's stream ended before " + what);
    }
}
