using Brain.Children;
using Brain.Windows;
using static Brain.Children.ClaudeStream;

namespace Brain.Code;

/// <summary>
/// One session of brain code: a <c>claude -p --agent &lt;agent&gt;</c> in its folder, on the user's own logged-in
/// claude, which reads the user's words as stream-json. It starts through <see cref="ClaudeRuns"/>, the one door, so it
/// and everything it starts stop with <see cref="Stop"/> and with brain code's server. Claude Code keeps the session as
/// it would in a terminal, so its id is a Claude Code session id: a new session is given one, and a session moved in
/// from a terminal continues by its own. What the window draws is read from the session's transcript, which its
/// <see cref="TranscriptWatch"/> finds and watches; its <see cref="SessionClaude"/> says whether it is answering, which
/// session id it runs as, and the text its agent is writing now, which the window shows until the transcript holds it.
/// Every change goes to <c>changed</c>, and the agent's text to <c>streamed</c>. An interrupt ends the agent's turn and
/// leaves the session alive. A tool call that would ask the user's permission waits in its <see cref="PermissionAsks"/>
/// until he answers in the window; once the session ends or its turn is interrupted, each is denied. Its claude runs
/// with <see cref="AskVariable"/> set to its id and <see cref="ProjectVariable"/> to its folder, so a <c>brain ask</c>
/// it runs finds its project's window and its session there; what it asks stays in its <see cref="SessionQuestions"/>,
/// and once the session ends, each open ask ends with it and goes to <c>unanswered</c>. The commands a
/// <c>brain execute</c> it runs gives the user stay in its <see cref="SessionExecutes"/>, and a run of them that did
/// not succeed in his terminal reaches claude as his next message. A session that had ended when brain code reloaded on
/// a new build comes back as it was shown: ended, with no claude, and its conversation read from its transcript.
/// </summary>
internal sealed class CodeSession : IDisposable
{
    /// <summary>The variable that tells <c>brain ask</c> the session it runs in: the session's id.</summary>
    public const string AskVariable = "BRAIN_CODE_SESSION";

    /// <summary>
    /// The variable that tells <c>brain ask</c> the project whose window runs its session: the session's folder.
    /// </summary>
    public const string ProjectVariable = "BRAIN_CODE_PROJECT";

    /// <summary>The most of the user's first words the window is sent: the whole of a long one would ride every list.</summary>
    private const int PromptLength = 2000;

    /// <summary>What a permission request and a <c>brain ask</c> the interrupted turn left open are told.</summary>
    private const string InterruptedWhy = "The user interrupted the turn in brain code's window.";

    private readonly ClaudeFiles claude;
    private readonly SessionClaude running;
    private readonly TranscriptWatch watch;
    private readonly DateTimeOffset started;
    private readonly Action<string> changed;
    private readonly Action<string> streamed;
    private readonly Action<string, CodeQuestions> unanswered;
    private readonly SentAgents sent = new();
    private readonly SessionStats stats = new();
    private readonly PermissionAsks asks = new();
    private readonly SessionQuestions questions = new();
    private readonly SessionExecutes executes = new();

    private CodeSession(string id, string agent, string cwd, ClaudeFiles claude, SessionClaude running, DateTimeOffset started, Action<string> changed, Action<string> streamed, Action<string, CodeQuestions> unanswered)
    {
        Id = id;
        Agent = agent;
        Cwd = cwd;
        this.claude = claude;
        this.running = running;
        this.started = started;
        this.changed = changed;
        this.streamed = streamed;
        this.unanswered = unanswered;
        watch = new TranscriptWatch(claude, () => changed(Id), running.Lost);
    }

    /// <summary>The id the window knows the session by: the Claude Code session id it started as.</summary>
    public string Id { get; }

    public string Agent { get; }

    public string Cwd { get; }

    /// <summary>
    /// The arguments of the session's command line: the agent, typed events in and out with the text as it streams, the
    /// settings that hand each permission request to the window of <paramref name="project"/> through
    /// <paramref name="brain"/>, and <paramref name="session"/> with its id: <c>--session-id</c> for a new session,
    /// <c>--resume</c> for one it continues.
    /// </summary>
    public static IReadOnlyList<string> Arguments(string agent, string brain, string session, string id, string project) =>
        ["-p", "--agent", agent, .. Flags, "--include-partial-messages", "--settings", PermissionHook.Settings(brain, id, project), session, id];

    /// <summary>
    /// Starts a session of <paramref name="agent"/> in <paramref name="cwd"/>: a new one, or the Claude Code session
    /// <paramref name="resume"/> continued. <paramref name="program"/> is <c>claude</c>; a test names a stand-in.
    /// </summary>
    public static CodeSession Start(string program, string agent, string cwd, string? resume, ClaudeFiles claude, Action<string> changed, Action<string> streamed, Action<string, CodeQuestions> unanswered)
    {
        var id = Guid.NewGuid().ToString("D");
        var session = "--session-id";
        if (resume is not null)
        {
            id = resume;
            session = "--resume";
        }

        var place = new RunPlace("code", "session", id, agent);
        // The hook runs this brain: the server is brain code --serve.
        var brain = Environment.ProcessPath ?? "brain";
        var info = Info(program, cwd, Arguments(agent, brain, session, id, cwd));
        info.Environment[AskVariable] = id;
        info.Environment[ProjectVariable] = cwd;
        var run = ClaudeRuns.Start(info, agent, place);
        var started = new CodeSession(id, agent, cwd, claude, SessionClaude.Of(id, run), run.Started, changed, streamed, unanswered);
        started.Follow();
        new Thread(started.Listen) { IsBackground = true, Name = "code " + id }.Start();
        return started;
    }

    /// <summary>A session that had ended when brain code reloaded, as it was shown: ended, with why, and no claude.</summary>
    public static CodeSession Ended(CodeCarried carried, ClaudeFiles claude, Action<string> changed, Action<string> streamed, Action<string, CodeQuestions> unanswered)
    {
        var ended = SessionClaude.Ended(carried.Id, carried.Problem);
        var session = new CodeSession(carried.Id, carried.Agent, carried.Cwd, claude, ended, carried.Started, changed, streamed, unanswered);
        session.Follow();
        return session;
    }

    /// <summary>The session as a reload carries it: by the Claude Code session id it runs as now.</summary>
    public CodeCarried Carried()
    {
        var now = running.State();
        return new CodeCarried(now.RunsAs, Agent, Cwd, now.Alive, now.Problem, started);
    }

    /// <summary>The session as the window lists it.</summary>
    public CodeSessionView View()
    {
        var now = running.State();
        IReadOnlyList<RunningJob> jobs = [];
        if (now.Alive)
        {
            jobs = running.Running();
        }

        var agents = 0;
        string? name = null;
        string? prompt = null;
        if (Follow() is { } read)
        {
            agents = sent.Running(read, RunningClaudes());
            name = read.Name();
            prompt = Prompted(read);
        }

        var title = name;
        if (title is null && prompt is not null)
        {
            title = Transcript.FirstWords(prompt);
        }

        return new CodeSessionView(Id, Agent, Cwd, now.Alive, now.Working, now.Problem, started, jobs, asks.All(), questions.All(), executes.All(), agents, name, title, prompt);
    }

    /// <summary>The claudes that can run the agents the session sent.</summary>
    private Claudes RunningClaudes() => running.Claudes(claude);

    /// <summary>The name the user gave the session with <c>/rename</c>, or null when it has none.</summary>
    public string? Name() => Follow()?.Name();

    /// <summary>The user's first words of the transcript <paramref name="read"/>, cut when long, or null when he said none.</summary>
    private static string? Prompted(Transcript read)
    {
        var prompt = read.FirstPrompt();
        if (prompt is null || prompt.Length <= PromptLength)
        {
            return prompt;
        }

        return prompt[..PromptLength] + "...";
    }

    /// <summary>
    /// A permission request of claude's, which waits for the user until he answers or the session ends. A subagent's
    /// names the Agent call that sent it, once its meta is written.
    /// </summary>
    public PermissionWait Ask(CodePermission asked)
    {
        string? call = null;
        if (asked.AgentId is { } agent)
        {
            call = Follow()?.SentBy(agent);
        }

        var wait = asks.Add(asked, call);
        changed(Id);
        return wait;
    }

    /// <summary>
    /// Asks the user the questions of <paramref name="document"/>, after the events the session's transcript holds now,
    /// where the window draws them, or after the events of the agent the session sent that asks, in that agent's view.
    /// They stay open until he answers or the session ends.
    /// </summary>
    public QuestionsWait AskQuestions(AskDocument document, DateTimeOffset asked)
    {
        var by = new CalledBy(null, 0, null);
        if (Follow() is { } read)
        {
            by = CalledBy.Find(read, sent, PendingCall.Ask, document.FirstLine(), questions.Claimed());
        }

        var wait = questions.Add(document, by, asked);
        changed(Id);
        return wait;
    }

    /// <summary>
    /// Gives the user the commands of <paramref name="document"/> to run, after the events the asker's transcript holds
    /// now, where the window draws them.
    /// </summary>
    public CodeExecute Execute(ExecuteDocument document, DateTimeOffset given)
    {
        var by = new CalledBy(null, 0, null);
        if (Follow() is { } read)
        {
            by = CalledBy.Find(read, sent, PendingCall.Execute, document.FirstLine(), executes.Claimed());
        }

        var executed = executes.Add(document, by, given);
        changed(Id);
        return executed;
    }

    /// <summary>Starts a run of the commands <paramref name="id"/>, at the user's click; refused when there are none.</summary>
    public CodeExecute Run(string? id)
    {
        var run = executes.Run(id);
        changed(Id);
        return run;
    }

    /// <summary>
    /// The end of a run of commands the session gave, <paramref name="ran"/>: one that did not succeed reaches claude as
    /// the user's next message, while the session runs; one that succeeded sends nothing. Null for the end of a run that
    /// is no longer heard, which changes nothing.
    /// </summary>
    public CodeExecute? Ran(CodeExecuteRan ran)
    {
        var heard = executes.Ran(ran);
        if (heard is null)
        {
            return null;
        }

        var (ended, failed) = heard.Value;
        if (failed is not null && running.State().Alive)
        {
            Say(failed, []);
        }

        changed(Id);
        return ended;
    }

    /// <summary>
    /// The user closed the terminal of a run of commands the session gave before they ended; claude is told nothing.
    /// Null for a run that is no longer heard, which changes nothing.
    /// </summary>
    public CodeExecute? Stopped(CodeExecuteStopped stopped)
    {
        var ended = executes.Stopped(stopped.Execute, stopped.Run);
        if (ended is not null)
        {
            changed(Id);
        }

        return ended;
    }

    /// <summary>Answers the request <paramref name="ask"/> with <paramref name="decision"/>; false when none of that id waits.</summary>
    public bool Answer(string? ask, CodeDecision decision)
    {
        if (!asks.Answer(ask, decision))
        {
            return false;
        }

        changed(Id);
        return true;
    }

    /// <summary>
    /// Every agent the session sent, in the order it sent them, each builder with its work's Navarone signals from
    /// <paramref name="signals"/>; none until claude wrote its transcript.
    /// </summary>
    public CodeSentList Agents(WorkSignals signals, Records records)
    {
        if (Follow() is not { } read)
        {
            return new CodeSentList([]);
        }

        return new CodeSentList(sent.All(read, RunningClaudes(), signals, new Landings(Cwd, records)));
    }

    /// <summary>
    /// The session's statistics: the open agent's usage and each agent's it sent, and the quota as claude last reported
    /// it; empty until claude wrote the transcript.
    /// </summary>
    public CodeStats Stats()
    {
        if (Follow() is not { } read)
        {
            return new CodeStats(CodeUsage.None, [], running.Quota());
        }

        return stats.Of(read, Agent, running.Quota());
    }

    /// <summary>
    /// The user's answers to the open ask <paramref name="ask"/>: an agent that waits has them at once, and one that went
    /// on hears them as the user's next message. Refused when they do not answer it or the session stopped.
    /// </summary>
    public CodeQuestions Reply(string? ask, IReadOnlyList<AskReply>? replies)
    {
        var (answered, text) = questions.Answer(ask, replies);
        return Settled(answered, text);
    }

    /// <summary>
    /// The user's word that he closes the open ask <paramref name="ask"/> unanswered: an agent that waits has it at
    /// once, and one that went on hears it as the user's next message. Refused when no such ask is open.
    /// </summary>
    public CodeQuestions Dismiss(string? ask)
    {
        var (closed, text) = questions.Dismiss(ask);
        return Settled(closed, text);
    }

    /// <summary>
    /// An ask the user settled: an agent that went on hears <paramref name="text"/> as his next message.
    /// </summary>
    private CodeQuestions Settled(CodeQuestions settled, string text)
    {
        if (!settled.Wait)
        {
            Say(text, []);
        }

        changed(Id);
        return settled;
    }

    /// <summary>
    /// The agent the session's call <paramref name="toolUseId"/> sent, as its own view draws it, with the trail of the
    /// work it is part of; refused when the session sent no agent by that call.
    /// </summary>
    public CodeAgentView Sent(string toolUseId, WorkSignals signals, Records records)
    {
        var none = $"this session sent no agent by the call {toolUseId}";
        if (Follow() is not { } read)
        {
            throw new BrainException(none);
        }

        if (sent.View(read, RunningClaudes(), toolUseId, signals, new Landings(Cwd, records)) is not { } view)
        {
            throw new BrainException(none);
        }

        return view;
    }

    /// <summary>
    /// The session's conversation from the event numbered <paramref name="from"/> of the reading <paramref name="seen"/>,
    /// with the text its agent is writing now; not found until claude wrote its transcript.
    /// </summary>
    public CodeConversation Conversation(int from, string? seen)
    {
        var read = Follow();
        if (read is null)
        {
            return new CodeConversation(0, [], Found: false);
        }

        return read.From(from, seen, running.Live());
    }

    /// <summary>
    /// The conversation of the agent the session's call <paramref name="toolUseId"/> sent, read only, from the event
    /// numbered <paramref name="from"/> of the reading <paramref name="seen"/>.
    /// The agents it sent in turn keep their transcripts beside the session's too.
    /// </summary>
    public CodeConversation Subagent(string toolUseId, int from, string? seen)
    {
        var read = Follow();
        if (read is null)
        {
            return new CodeConversation(0, [], Found: false);
        }

        if (sent.Of(read, toolUseId) is not { } agent)
        {
            return new CodeConversation(0, [], Found: false);
        }

        return agent.From(from, seen);
    }

    /// <summary>The user's words and the images he attached to them, sent to claude; refused once it stopped.</summary>
    public void Say(string words, IReadOnlyList<ImageBlock> images)
    {
        running.Say(words, images);
        changed(Id);
    }

    /// <summary>
    /// Ends the agent's turn, as Ctrl+C does in a terminal: claude is asked over its input, and reads the next words once the
    /// turn ended. Claude Code stops the agents the session sent in the background with it, so every permission request
    /// that waits is denied, and every open <c>brain ask</c> that waits (<c>wait: true</c>) ends unanswered while a later one is asked as
    /// any other; an ask that does not wait stays open, since its agent went on.
    /// False when no turn runs, so nothing is interrupted, since claude would stop those agents even then; refused once
    /// the session stopped.
    /// </summary>
    public bool Interrupt()
    {
        if (!running.Interrupt())
        {
            return false;
        }

        asks.Deny(InterruptedWhy);
        Unanswered(questions.EndWaiting(InterruptedWhy));
        changed(Id);
        return true;
    }

    /// <summary>
    /// Ends the process <paramref name="pid"/> the session's claude started, with everything below it; the session and
    /// its turn go on. False when it runs no more, as every process of a session that stopped; refused for a process the
    /// session did not start.
    /// </summary>
    public bool End(int pid)
    {
        if (!running.State().Alive)
        {
            return false;
        }

        var ended = running.End(pid);
        changed(Id);
        return ended;
    }

    /// <summary>Stops claude and everything it started. The transcript stays, so the session can be continued.</summary>
    public void Stop()
    {
        if (!running.Stopping())
        {
            return;
        }

        watch.Stop();
        asks.End("The session was closed in brain code's window before the user answered.");
        EndQuestions("The session was closed in brain code's window before the user answered.");
        running.Kill();
        changed(Id);
    }

    public void Dispose()
    {
        Stop();
        watch.Dispose();
        running.Dispose();
    }

    /// <summary>The session's transcript once claude wrote it, watched from then on; null before.</summary>
    private Transcript? Follow() => watch.Follow(running.RunsAs);

    /// <summary>
    /// Reads claude's events until it ends. Any event may follow a write to the transcript, so each looks for one not
    /// found yet; the agent's text is streamed, any other event a change. Once claude ended, every ask that waits ends.
    /// </summary>
    private void Listen()
    {
        running.Listen(Streamed, Heard, () => watch.Found(running.RunsAs) is not null);
        asks.End("The session ended before the user answered.");
        EndQuestions("The session ended before the user answered.");
        changed(Id);
    }

    /// <summary>The agent's text grew.</summary>
    private void Streamed()
    {
        Follow();
        streamed(Id);
    }

    /// <summary>Claude said something other than text: the session changed.</summary>
    private void Heard()
    {
        Follow();
        changed(Id);
    }

    /// <summary>Ends every open ask, and every later one, with <paramref name="why"/>: the session ended.</summary>
    private void EndQuestions(string why) => Unanswered(questions.End(why));

    /// <summary>Each ask that ended before the user answered it goes to <c>unanswered</c>.</summary>
    private void Unanswered(IReadOnlyList<CodeQuestions> ended)
    {
        foreach (var asked in ended)
        {
            unanswered(Id, asked);
        }
    }
}
