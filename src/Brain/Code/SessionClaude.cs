using System.Globalization;
using System.Text.Json;
using Brain.Children;
using static Brain.Children.ClaudeStream;

namespace Brain.Code;

/// <summary>
/// The claude a session of brain code runs, over stream-json: the lines written to its input, the user's words and an
/// interrupt, the events read from its output, and the state they leave. Its output says whether it is answering, which
/// session id it runs as, why a turn failed, and the text its agent is writing now. A session that had ended when brain
/// code reloaded has no claude: it is ended, with why, and nothing can be sent to it.
/// </summary>
internal sealed class SessionClaude : IDisposable
{
    private const int ErrorLines = 20;

    /// <summary>The id of each interrupt request opens with this, so its control response is known.</summary>
    private const string InterruptPrefix = "interrupt-";
    private static readonly TimeSpan Exit = TimeSpan.FromSeconds(5);

    private readonly Lock gate = new();
    private readonly ClaudeRun? run;
    private readonly Queue<string> errors = new();
    private readonly LiveText live = new();
    private string runsAs;
    private bool working;
    private bool exited;
    private bool stopped;
    private bool interrupting;
    private int interrupts;
    private string? problem;
    private CodeQuota? quota;

    private SessionClaude(string runsAs, ClaudeRun? run)
    {
        this.runsAs = runsAs;
        this.run = run;
    }

    /// <summary>The Claude Code session id claude runs as now: the one it started as until its init names another.</summary>
    public string RunsAs
    {
        get
        {
            lock (gate)
            {
                return runsAs;
            }
        }
    }

    /// <summary>The claude of <paramref name="started"/>, run as <paramref name="id"/>, its stderr kept for why it ended.</summary>
    public static SessionClaude Of(string id, ClaudeRun started)
    {
        var claude = new SessionClaude(id, started);
        started.Process.ErrorDataReceived += (_, line) => claude.Error(line.Data);
        started.Process.BeginErrorReadLine();
        return claude;
    }

    /// <summary>A session that had ended when brain code reloaded: no claude, ended with <paramref name="why"/>.</summary>
    public static SessionClaude Ended(string id, string? why)
    {
        var claude = new SessionClaude(id, null);
        claude.exited = true;
        claude.problem = why;
        return claude;
    }

    /// <summary>The state the session is in, read at once.</summary>
    public ClaudeState State()
    {
        lock (gate)
        {
            return new ClaudeState(runsAs, !exited && !stopped, working, problem);
        }
    }

    /// <summary>
    /// The claudes that can run the agents the session sent: this one, from when it started, null when it does not run,
    /// and any other claude of the session <paramref name="claude"/> knows, as the terminal's copy of a session moved in,
    /// until the user closes it. An agent runs inside the claude that sent it.
    /// </summary>
    public Claudes Claudes(ClaudeFiles claude)
    {
        DateTimeOffset? live = null;
        string session;
        lock (gate)
        {
            session = runsAs;
            if (run is not null && !exited && !stopped)
            {
                live = run.Started;
            }
        }

        int? own = run?.Process.Id;
        return new Claudes(live, () => claude.RunsElsewhere(session, own));
    }

    /// <summary>The processes claude started that still run; none without a claude.</summary>
    public IReadOnlyList<RunningJob> Running()
    {
        if (run is null)
        {
            return [];
        }

        return run.Running();
    }

    /// <summary>The text the agent is writing now, or null.</summary>
    public CodeLive? Live() => live.Now();

    /// <summary>The user's words and the images he attached to them, sent to claude; refused once it stopped.</summary>
    public void Say(string words, IReadOnlyList<ImageBlock> images)
    {
        lock (gate)
        {
            Send(UserMessage(words, images));
            working = true;
            problem = null;
        }
    }

    /// <summary>
    /// Ends the agent's turn, as Ctrl+C does in a terminal: claude is asked over its input, and reads the next words once
    /// the turn ended. False when no turn runs; refused once the session stopped.
    /// </summary>
    public bool Interrupt()
    {
        lock (gate)
        {
            BrainException.ThrowIf(Gone());
            if (!working)
            {
                return false;
            }

            interrupts++;
            Send(InterruptRequest(InterruptPrefix + interrupts.ToString(CultureInfo.InvariantCulture)));
            interrupting = true;
            problem = null;
            return true;
        }
    }

    /// <summary>
    /// Ends the process <paramref name="pid"/> claude started, with everything below it. False when it runs no more, as
    /// every process without a claude; refused for a process claude did not start.
    /// </summary>
    public bool End(int pid)
    {
        if (run is null)
        {
            return false;
        }

        return run.End(pid);
    }

    /// <summary>Marks the session stopped, so nothing more is sent to claude; false when it already was.</summary>
    public bool Stopping()
    {
        lock (gate)
        {
            if (stopped)
            {
                return false;
            }

            stopped = true;
            working = false;
            return true;
        }
    }

    /// <summary>Stops claude and everything it started.</summary>
    public void Kill() => run?.Stop();

    /// <summary>The session can no longer show what it is: <paramref name="why"/> is its problem.</summary>
    public void Lost(string why)
    {
        lock (gate)
        {
            problem = why;
        }
    }

    /// <summary>
    /// Reads claude's events, one JSON object a line, until it ends: the agent's text goes to <paramref name="text"/>,
    /// and every other event to <paramref name="heard"/>. Then the session has ended, and its problem says the exit
    /// status, whether claude <paramref name="wrote"/> its transcript, and the last of its stderr.
    /// </summary>
    // navarone: 0000233
    public void Listen(Action text, Action heard, Func<bool> wrote)
    {
        if (run is null)
        {
            return;
        }

        try
        {
            while (run.Process.StandardOutput.ReadLine() is { } line)
            {
                Event(line, text, heard);
            }

            run.Process.WaitForExit(Exit);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // The pipe broke as the process went.
        }

        var transcript = wrote();
        lock (gate)
        {
            exited = true;
            working = false;
            if (!stopped)
            {
                problem = ExitProblem(run, transcript);
            }
        }
    }

    public void Dispose() => run?.Dispose();

    /// <summary>
    /// Why the session stopped by itself, under the gate: the exit status of <paramref name="ended"/>, whether claude
    /// <paramref name="wrote"/> its transcript, and claude's last errors.
    /// </summary>
    // navarone: 0000235
    private string ExitProblem(ClaudeRun ended, bool wrote)
    {
        var code = "unknown";
        if (ended.Process.HasExited)
        {
            code = ended.Process.ExitCode.ToString(CultureInfo.InvariantCulture);
        }

        var why = $"the session stopped, exit {code}";
        if (!wrote)
        {
            why += ", and claude wrote no transcript";
        }

        if (errors.Count > 0)
        {
            why += ": " + string.Join('\n', errors);
        }

        return why;
    }

    /// <summary>Writes one line to claude's input, under the gate; refused once the session stopped.</summary>
    private void Send(string line)
    {
        BrainException.ThrowIf(Gone());
        if (run is null)
        {
            throw new BrainException("this session had ended before brain code reloaded; start it again with brain code --resume " + runsAs);
        }

        try
        {
            run.Process.StandardInput.WriteLine(line);
            run.Process.StandardInput.Flush();
        }
        catch (IOException error)
        {
            throw new BrainException($"the session stopped: {error.Message}");
        }
    }

    /// <summary>Why nothing can be sent to claude any more, under the gate, or null while it runs.</summary>
    private string? Gone()
    {
        if (exited || stopped)
        {
            return "this session stopped; start it again with brain code --resume " + runsAs;
        }

        return null;
    }

    /// <summary>One of claude's events, the whole line, said to <paramref name="text"/> or <paramref name="heard"/>; one that is no JSON is skipped.</summary>
    private void Event(string line, Action text, Action heard)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return;
        }

        bool written;
        using (document)
        {
            written = Heard(document.RootElement);
        }

        if (written)
        {
            text();
            return;
        }

        heard();
    }

    /// <summary>
    /// What one event does: a partial event of the agent's own text grows the live text, and init begins a turn, a control
    /// response answers an interrupt and a result ends it; a rate-limit event keeps the usage limit it reports. True when
    /// it was text.
    /// </summary>
    private bool Heard(JsonElement root)
    {
        var type = Text(root, "type");
        var subtype = Text(root, "subtype");
        var top = !root.TryGetProperty("parent_tool_use_id", out var parent) || parent.ValueKind == JsonValueKind.Null;
        if (type == "rate_limit_event")
        {
            Reported(root);
            return false;
        }

        var text = type == "stream_event" && top;
        if (text)
        {
            live.Streamed(root);
        }

        lock (gate)
        {
            if (type == "system" && subtype == "init")
            {
                Began(root);
            }

            if (type == "control_response")
            {
                Answered(root);
            }

            if (type == "result" && top)
            {
                Ended(root);
            }
        }

        return text;
    }

    /// <summary>The usage limit as claude last reported it, or null before it did: claude reports it with each turn.</summary>
    public CodeQuota? Quota()
    {
        lock (gate)
        {
            return quota;
        }
    }

    /// <summary>Keeps the usage limit a <c>rate_limit_event</c> reports, when it names a window.</summary>
    private void Reported(JsonElement root)
    {
        var reported = UsageLimit.Of(root);
        lock (gate)
        {
            quota = reported ?? quota;
        }
    }

    /// <summary>
    /// A turn begins, under the gate: claude says init at the start of each, a turn of words it queued while the last
    /// ran among them, with the session id it runs as.
    /// </summary>
    private void Began(JsonElement init)
    {
        working = true;
        var id = Text(init, "session_id");
        if (ClaudeFiles.IsSessionId(id))
        {
            runsAs = id;
        }
    }

    /// <summary>
    /// claude's answer to a control request, under the gate: an interrupt it refused leaves the turn running, says why,
    /// and the user can stop it again.
    /// </summary>
    private void Answered(JsonElement answer)
    {
        if (!answer.TryGetProperty("response", out var response))
        {
            return;
        }

        if (!Text(response, "request_id").StartsWith(InterruptPrefix, StringComparison.Ordinal))
        {
            return;
        }

        if (Text(response, "subtype") != "error")
        {
            return;
        }

        interrupting = false;
        problem = "the interrupt was refused: " + Text(response, "error");
    }

    /// <summary>
    /// A result ends the turn, under the gate, and the text it was writing with it. One that is an error says why the
    /// turn failed, unless it is the abort of the turn the user interrupted.
    /// </summary>
    private void Ended(JsonElement result)
    {
        working = false;
        live.End();
        var interrupted = interrupting;
        interrupting = false;
        if (!result.TryGetProperty("is_error", out var failed) || failed.ValueKind != JsonValueKind.True)
        {
            return;
        }

        if (interrupted && Text(result, "terminal_reason").StartsWith("aborted", StringComparison.Ordinal))
        {
            return;
        }

        problem = "the turn failed: " + Text(result, "result");
    }

    private void Error(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (gate)
        {
            errors.Enqueue(line);
            while (errors.Count > ErrorLines)
            {
                errors.Dequeue();
            }
        }
    }
}

/// <summary>The state of a session's claude at one moment: the id it runs as, whether it runs, answers, and why it failed.</summary>
internal sealed record ClaudeState(string RunsAs, bool Alive, bool Working, string? Problem);
