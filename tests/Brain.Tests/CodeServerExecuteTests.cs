using System.Net;
using System.Text.Json;

namespace Brain.Tests;

/// <summary>
/// brain execute in brain code's server: a session's commands wait in it for the user's click and nothing runs; a click
/// starts a numbered run of them in the session's folder; a run that did not reach its last command with exit code 0
/// reaches claude as the user's next message with its command, its exit code and its output, one that succeeded sends
/// nothing, and one whose terminal he closed first stops and sends nothing; only the last run is heard, once, and any
/// other end is dropped quietly; no page of another origin starts or ends a run; and in a real browser, Run runs the commands in a terminal of
/// the session's workspace and the agent hears of the one that failed.
/// </summary>
public sealed partial class CodeServerTests
{
    private static object Commands(params string[] commands) => new { commands };

    [Fact]
    public async Task CommandsWaitForTheClickAndARunThatFailedReachesClaudeAsTheUsersMessage()
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();

        var given = await Json(await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = Commands("scripts/build.sh", "tests/run.sh") }), key: Key()));
        var execute = given.RootElement.GetProperty("id").GetString()!;
        var open = await Json(await Send(HttpMethod.Get, "/api/sessions", token: token));
        var run = await Json(await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), token: token, origin: server.Origin));
        var failed = await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 1, 2, 3, "Failed: 1"), token: token, origin: server.Origin);
        var again = await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 1, 2, 3, "Failed: 1"), token: token, origin: server.Origin);
        var after = await Json(await Send(HttpMethod.Get, "/api/sessions", token: token));

        var waiting = open.RootElement.GetProperty("sessions")[0].GetProperty("executes")[0];
        Assert.Equal("open", waiting.GetProperty("state").GetString());
        Assert.Equal("tests/run.sh", waiting.GetProperty("commands")[1].GetString());
        Assert.Equal(1, run.RootElement.GetProperty("run").GetInt32());
        Assert.Equal(project, run.RootElement.GetProperty("folder").GetString());
        Assert.Equal("scripts/build.sh", run.RootElement.GetProperty("commands")[0].GetString());
        Assert.Equal(HttpStatusCode.NoContent, failed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        var ended = after.RootElement.GetProperty("sessions")[0].GetProperty("executes")[0];
        Assert.Equal("failed", ended.GetProperty("state").GetString());
        Assert.Equal(3, ended.GetProperty("last").GetProperty("exit").GetInt32());
        Assert.True(SpinWait.SpinUntil(() => Said().Contains("command 2 of 2 failed with exit code 3", StringComparison.Ordinal), Wait), Said());
        Assert.Contains("Failed: 1", Said(), StringComparison.Ordinal);
        var records = Records();
        Assert.Contains("\"execute\"", records, StringComparison.Ordinal);
        Assert.Contains("\"execute.run\"", records, StringComparison.Ordinal);
        Assert.Contains("\"execute.ran\"", records, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run that ends with exit code 0 before its last command, as a command that exits the shell does, did not
    /// succeed: the agent hears that the commands after it did not run.
    /// </summary>
    [Fact]
    public async Task ARunThatEndsWithZeroBeforeItsLastCommandDidNotSucceed()
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();
        var given = await Json(await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = Commands("exit", "tests/run.sh") }), key: Key()));
        var execute = given.RootElement.GetProperty("id").GetString()!;

        await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), token: token, origin: server.Origin);
        await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 1, 1, 0, string.Empty), token: token, origin: server.Origin);
        var after = await Json(await Send(HttpMethod.Get, "/api/sessions", token: token));

        Assert.Equal("failed", after.RootElement.GetProperty("sessions")[0].GetProperty("executes")[0].GetProperty("state").GetString());
        Assert.True(SpinWait.SpinUntil(() => Said().Contains("command 1 of 2 ended the chain with exit code 0", StringComparison.Ordinal), Wait), Said());
        Assert.Contains("The commands after it did not run.", Said(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The user closed a run's terminal before the commands ended: the commands say it stopped, the agent hears nothing,
    /// and the shell's end that comes after is not heard.
    /// </summary>
    [Fact]
    public async Task ARunWhoseTerminalWasClosedStopsAndTellsTheAgentNothing()
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();
        var given = await Json(await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = Commands("sleep 60") }), key: Key()));
        var execute = given.RootElement.GetProperty("id").GetString()!;

        await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), token: token, origin: server.Origin);
        var stopped = await Send(HttpMethod.Post, "/api/execute/stopped", Json(new { session = id, execute, run = 1 }), token: token, origin: server.Origin);
        var late = await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 1, 1, 129, "hung up"), token: token, origin: server.Origin);
        var after = await Json(await Send(HttpMethod.Get, "/api/sessions", token: token));

        Assert.Equal(HttpStatusCode.NoContent, stopped.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, late.StatusCode);
        Assert.Equal("stopped", after.RootElement.GetProperty("sessions")[0].GetProperty("executes")[0].GetProperty("state").GetString());
        await Task.Delay(300);
        Assert.DoesNotContain("your commands", Said(), StringComparison.Ordinal);
        Assert.Contains("execute.stopped", Records(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunThatSucceededSendsNothingAndOnlyTheLastRunIsHeard()
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();
        var given = await Json(await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = Commands("git status") }), key: Key()));
        var execute = given.RootElement.GetProperty("id").GetString()!;

        await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), token: token, origin: server.Origin);
        var second = await Json(await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), token: token, origin: server.Origin));
        var stale = await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 1, 1, 1, "old"), token: token, origin: server.Origin);
        var beyond = await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 2, 2, 1, "no such command"), token: token, origin: server.Origin);
        var succeeded = await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 2, 1, 0, "clean"), token: token, origin: server.Origin);
        var after = await Json(await Send(HttpMethod.Get, "/api/sessions", token: token));

        Assert.Equal(2, second.RootElement.GetProperty("run").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, stale.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, beyond.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, succeeded.StatusCode);
        Assert.Equal("succeeded", after.RootElement.GetProperty("sessions")[0].GetProperty("executes")[0].GetProperty("state").GetString());
        await Task.Delay(300);
        Assert.DoesNotContain("your commands", Said(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Bad commands and an unknown session are refused, brain execute's call needs the key, and only brain code's own
    /// page starts or ends a run: a POST from another origin, a workspace's among them, is refused and starts nothing.
    /// </summary>
    [Fact]
    public async Task NoPageOfAnotherOriginStartsOrEndsARun()
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();
        var given = await Json(await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = Commands("touch forged") }), key: Key()));
        var execute = given.RootElement.GetProperty("id").GetString()!;

        var bad = await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = Commands(" ") }), key: Key());
        var unknown = await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = Guid.NewGuid().ToString("D"), execute = Commands("ls") }), key: Key());
        var keyless = await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = Commands("ls") }));
        var elsewhere = await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), token: token, origin: "http://evil.example");
        var framed = await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), token: token, origin: "http://127.0.0.1:4711");
        var sessionless = await Send(HttpMethod.Post, "/api/execute/run", Json(new { session = id, execute }), origin: server.Origin);
        var ended = await Send(HttpMethod.Post, "/api/execute/ran", Ran(id, execute, 1, 1, 1, "forged"), token: token, origin: "http://evil.example");
        var listed = await Json(await Send(HttpMethod.Get, "/api/sessions", token: token));

        Assert.Equal(HttpStatusCode.Conflict, bad.StatusCode);
        Assert.Contains("command 1 is empty", await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, keyless.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, framed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionless.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, ended.StatusCode);
        var waiting = listed.RootElement.GetProperty("sessions")[0].GetProperty("executes")[0];
        Assert.Equal("open", waiting.GetProperty("state").GetString());
        Assert.Equal(0, waiting.GetProperty("runs").GetInt32());
        Assert.False(File.Exists(Path.Combine(project, "forged")));
        Assert.Empty(workspaces);
    }

    /// <summary>
    /// The window in a real browser: the commands show in the conversation and nothing runs; Run shows the session's
    /// code, whose workspace runs them in a new terminal of the project, stops at the one that failed, and the agent hears
    /// of it with its output.
    /// </summary>
    [WindowFact]
    public async Task RunRunsTheCommandsInATerminalOfTheWorkspaceAndTheAgentHearsOfTheOneThatFailed()
    {
        var window = await Headless.Open(windows[0], Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("document.querySelector('.code-new') !== null", "true").ConfigureAwait(false);
            var id = await StartSession().ConfigureAwait(false);
            await window.Until("document.querySelector('.code-session')?.getAttribute('aria-current')", "true").ConfigureAwait(false);
            var given = Commands("echo \"made $((6*7))\" > made.txt", "sh -c 'echo broke; exit 3'", "touch never");
            await Send(HttpMethod.Post, "/api/key/execute", Json(new { session = id, execute = given }), key: Key()).ConfigureAwait(false);

            await window.Until("document.querySelectorAll('#conversation .commands .commands-line').length", "3").ConfigureAwait(false);
            await Task.Delay(300).ConfigureAwait(false);
            Assert.Empty(workspaces);
            Assert.False(File.Exists(Path.Combine(project, "made.txt")));

            await window.Eval("document.querySelector('#conversation .commands .button.yes').click()").ConfigureAwait(false);
            await window.Until("document.querySelector('.code').dataset.view", "workspace").ConfigureAwait(false);
            Assert.True(SpinWait.SpinUntil(() => Said().Contains("command 2 of 3 failed with exit code 3", StringComparison.Ordinal), Headless.Wait), Said());
            await window.Until("document.querySelector('#conversation .commands')?.dataset.state", "failed").ConfigureAwait(false);

            Assert.Contains("broke", Said(), StringComparison.Ordinal);
            Assert.Equal("made 42", (await File.ReadAllTextAsync(Path.Combine(project, "made.txt")).ConfigureAwait(false)).Trim());
            Assert.False(File.Exists(Path.Combine(project, "never")));
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The Terminal button and Alt+T of the strip each show the code of the session in view, and its workspace opens a
    /// new terminal in the project, a plain shell that no command ran.
    /// </summary>
    [WindowFact]
    public async Task TheTerminalButtonAndAltTShowTheCodeAndOpenANewTerminalOfTheProject()
    {
        var window = await Headless.Open(windows[0], Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("document.querySelector('.code-new') !== null", "true").ConfigureAwait(false);
            await StartSession().ConfigureAwait(false);
            await window.Until("document.querySelector('.code-session')?.getAttribute('aria-current')", "true").ConfigureAwait(false);
            Assert.Empty(workspaces);

            await window.Eval("[...document.querySelectorAll('.strip .tab')].find((tab) => tab.textContent.trim() === 'Terminal').click()").ConfigureAwait(false);
            await window.Until("document.querySelector('.code').dataset.view", "workspace").ConfigureAwait(false);
            Assert.True(await WorkspaceLogged("terminal.open").ConfigureAwait(false), "the button opened no terminal");
            await window.Eval("document.dispatchEvent(new KeyboardEvent('keydown', { key: 't', code: 'KeyT', altKey: true, bubbles: true, cancelable: true }))").ConfigureAwait(false);
            Assert.True(await WorkspaceLogged("terminal.open", 2).ConfigureAwait(false), "Alt+T opened no second terminal");
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The end of run <paramref name="run"/> of the commands <paramref name="execute"/>, as the window says it.</summary>
    private static string Ran(string session, string execute, int run, int at, int exit, string tail) =>
        JsonSerializer.Serialize(new { session, execute, run, at, exit, tail });
}
