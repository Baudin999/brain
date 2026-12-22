using System.Globalization;

namespace Brain.Code;

/// <summary>
/// The commands one session gave the user through <c>brain execute</c>, in the order it gave them, in memory only. Each
/// waits for his click; a click starts a run, numbered, and the workspace's terminal says how the run ended, or that he
/// closed it first. Only the last run of each is heard, and only once, so a run he started again leaves the earlier one
/// unheard. Every one stays, so the window can draw it where it was given.
/// </summary>
internal sealed class SessionExecutes
{
    private readonly Lock gate = new();
    private readonly List<CodeExecute> given = [];
    private readonly HashSet<string> claimed = new(StringComparer.Ordinal);
    private int numbered;

    /// <summary>The Bash calls whose commands were added, which no later <c>brain execute</c> comes from.</summary>
    public IReadOnlySet<string> Claimed()
    {
        lock (gate)
        {
            return new HashSet<string>(claimed, StringComparer.Ordinal);
        }
    }

    /// <summary>Adds the commands of <paramref name="document"/>, given at <paramref name="at"/> by <paramref name="by"/>.</summary>
    public CodeExecute Add(ExecuteDocument document, CalledBy by, DateTimeOffset at)
    {
        lock (gate)
        {
            numbered++;
            var id = "commands-" + numbered.ToString(CultureInfo.InvariantCulture);
            if (by.Bash is { } bash)
            {
                claimed.Add(bash);
            }

            var executed = new CodeExecute(id, by.At, at, document.Commands ?? [], CodeExecute.Open, 0, Call: by.Call);
            given.Add(executed);
            return executed;
        }
    }

    /// <summary>Starts a new run of the commands <paramref name="id"/>, at the user's click; refused when there are none.</summary>
    public CodeExecute Run(string? id)
    {
        lock (gate)
        {
            var at = Find(id);
            var running = given[at] with { State = CodeExecute.Running, Runs = given[at].Runs + 1, Last = null };
            given[at] = running;
            return running;
        }
    }

    /// <summary>
    /// The end of a run, <paramref name="ran"/>: the commands as it left them, and the text the agent reads when it did
    /// not reach the last command with exit code 0, null when it did. Only a run that is the last one and still runs is
    /// heard; any other end, of a run started again or one already heard, is null. Refused for a command the commands do
    /// not have.
    /// </summary>
    public (CodeExecute Ended, string? Failed)? Ran(CodeExecuteRan ran)
    {
        lock (gate)
        {
            var at = Find(ran.Execute);
            var running = given[at];
            if (!Runs(running, ran.Run))
            {
                return null;
            }

            if (ran.At < 1 || ran.At > running.Commands.Count)
            {
                throw new BrainException($"the commands {running.Id} have no command {ran.At}");
            }

            var succeeded = ran.Exit == 0 && ran.At == running.Commands.Count;
            var state = CodeExecute.Failed;
            if (succeeded)
            {
                state = CodeExecute.Succeeded;
            }

            var ended = running with { State = state, Last = new CodeExecuteEnd(ran.At, ran.Exit) };
            given[at] = ended;
            if (succeeded)
            {
                return (ended, null);
            }

            return (ended, ExecuteContract.Failed(ended, ran with { Tail = Tail(ran.Tail) }));
        }
    }

    /// <summary>
    /// The run <paramref name="run"/> of the commands <paramref name="id"/> stopped before they ended, as when the user
    /// closed its terminal: the commands as it left them, the agent told nothing. Null, and nothing changes, for a run
    /// that is not the last one or no longer runs.
    /// </summary>
    public CodeExecute? Stopped(string? id, int run)
    {
        lock (gate)
        {
            var at = Find(id);
            if (!Runs(given[at], run))
            {
                return null;
            }

            given[at] = given[at] with { State = CodeExecute.Stopped };
            return given[at];
        }
    }

    /// <summary>Every one, the oldest first.</summary>
    public IReadOnlyList<CodeExecute> All()
    {
        lock (gate)
        {
            return [.. given];
        }
    }

    /// <summary>The last of <paramref name="tail"/>, as much as the agent reads.</summary>
    private static string Tail(string? tail)
    {
        var all = tail ?? string.Empty;
        if (all.Length <= ExecuteContract.TailLength)
        {
            return all;
        }

        return all[^ExecuteContract.TailLength..];
    }

    /// <summary>Whether <paramref name="run"/> is the last run of <paramref name="executed"/> and still runs.</summary>
    private static bool Runs(CodeExecute executed, int run) => executed.State == CodeExecute.Running && executed.Runs == run;

    private int Find(string? id)
    {
        var at = given.FindIndex((one) => one.Id == id);
        if (at < 0)
        {
            throw new BrainException($"no commands {id} in this session");
        }

        return at;
    }
}
