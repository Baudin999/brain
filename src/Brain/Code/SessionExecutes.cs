using System.Globalization;

namespace Brain.Code;

/// <summary>
/// The commands one session gave the user through <c>brain execute</c>, in the order it gave them, in memory only. Each
/// waits for his click; a click starts a run, numbered, and the workspace's terminal says how the run ended. Only the
/// last run of each is heard, and only once, so a run he started again leaves the earlier one unheard. Every one stays,
/// so the window can draw it where it was given.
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
    public CodeExecute Add(ExecuteDocument document, AskedBy by, DateTimeOffset at)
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
    /// The end of a run, <paramref name="ran"/>: the commands as it left them, and the text the agent reads when a command
    /// failed, null when every one exited 0. Refused for a run that is not the last one, one already heard, and a command
    /// the commands do not have.
    /// </summary>
    public (CodeExecute Ended, string? Failed) Ran(CodeExecuteRan ran)
    {
        lock (gate)
        {
            var at = Find(ran.Execute);
            var running = given[at];
            if (running.State != CodeExecute.Running || ran.Run != running.Runs)
            {
                throw new BrainException($"run {ran.Run} of the commands {running.Id} is not the one that runs");
            }

            if (ran.At < 1 || ran.At > running.Commands.Count)
            {
                throw new BrainException($"the commands {running.Id} have no command {ran.At}");
            }

            var state = CodeExecute.Succeeded;
            if (ran.Exit != 0)
            {
                state = CodeExecute.Failed;
            }

            var ended = running with { State = state, Last = new CodeExecuteEnd(ran.At, ran.Exit) };
            given[at] = ended;
            if (ran.Exit == 0)
            {
                return (ended, null);
            }

            return (ended, ExecuteContract.Failed(ended, ran with { Tail = Tail(ran.Tail) }));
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
