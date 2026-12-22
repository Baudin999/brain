using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brain.Code;

/// <summary>
/// What <c>brain execute</c> reads on stdin: the commands the user may run, in the order they run. A field brain does
/// not know is refused, so a misspelt one never passes as one left out.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ExecuteDocument(IReadOnlyList<string>? Commands)
{
    /// <summary>The first line of the first command that is not blank, trimmed; empty when there is none.</summary>
    public string FirstLine()
    {
        if (Commands is not { Count: > 0 })
        {
            return string.Empty;
        }

        var lines = (Commands[0] ?? string.Empty).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return string.Empty;
        }

        return lines[0];
    }
}

/// <summary>
/// The commands of one <c>brain execute</c>, as the window draws them: their id in the session, how many of the asker's
/// events were written when they were given, so the window draws them after those, when they were given, the commands,
/// whether they wait for the user's click, run, or what their last run came to, or that he stopped it, how many times
/// he ran them, and the last run's end. Call is the id of the Agent call that sent the agent that gave them, null for
/// the session's own.
/// </summary>
internal sealed record CodeExecute(
    string Id,
    int At,
    DateTimeOffset Given,
    IReadOnlyList<string> Commands,
    string State,
    int Runs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CodeExecuteEnd? Last = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Call = null)
{
    /// <summary>The commands wait for the user's click: they never ran.</summary>
    public const string Open = "open";

    public const string Running = "running";

    /// <summary>Every command of the last run exited 0.</summary>
    public const string Succeeded = "succeeded";

    /// <summary>
    /// The last run ended short of success: a command exited other than 0, or one ended the chain with 0 before the last,
    /// as <c>exit</c> does; the ones after it did not run.
    /// </summary>
    public const string Failed = "failed";

    /// <summary>The user closed the last run's terminal before the commands ended.</summary>
    public const string Stopped = "stopped";
}

/// <summary>How a run ended: the command it ended on, numbered from 1, and that command's exit code.</summary>
internal sealed record CodeExecuteEnd(int At, int Exit);

/// <summary>The user closed the terminal of the run <c>Run</c> of the commands <c>Execute</c> before they ended.</summary>
internal sealed record CodeExecuteStopped(string? Session, string? Execute, int Run);

/// <summary>A <c>brain execute</c> handed to brain code's server: the session that gives it, and its commands.</summary>
internal sealed record CodeExecuteIn(string? Session, ExecuteDocument? Execute);

/// <summary>The server's word to <c>brain execute</c>: the id the commands wait under.</summary>
internal sealed record CodeExecuteOut(string Id);

/// <summary>The user's click on the commands <c>Execute</c> of a session, which runs them.</summary>
internal sealed record CodeExecuteRef(string? Session, string? Execute);

/// <summary>
/// What the window runs for a click: the run's number, the folder of the session, whose workspace opens the terminal,
/// and the commands.
/// </summary>
internal sealed record CodeExecuteRun(int Run, string Folder, IReadOnlyList<string> Commands);

/// <summary>
/// How the run <c>Run</c> of the commands <c>Execute</c> ended, as the workspace's terminal saw it: the command it ended
/// on, numbered from 1, its exit code, and the last of its output.
/// </summary>
internal sealed record CodeExecuteRan(string? Session, string? Execute, int Run, int At, int Exit, string? Tail);

/// <summary>
/// The contract of <c>brain execute</c>, held in one place for the command and the server alike: what a document must
/// say before it reaches the window, and the text the agent reads of a command that failed.
/// </summary>
internal static class ExecuteContract
{
    /// <summary>The most of a failed command's output the agent reads, its last characters.</summary>
    public const int TailLength = 4000;

    /// <summary>The document on <paramref name="json"/>; refused, with every problem it has, when it is no good execute.</summary>
    public static ExecuteDocument Read(string json)
    {
        ExecuteDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(json, CodeJson.Default.ExecuteDocument);
        }
        catch (JsonException error)
        {
            throw new BrainException($"brain execute reads no commands from this: {error.Message}");
        }

        return Checked(document);
    }

    /// <summary><paramref name="document"/> when it is a good execute; refused, with every problem it has, when not.</summary>
    public static ExecuteDocument Checked(ExecuteDocument? document)
    {
        var problems = Problems(document);
        if (document is null || problems.Count > 0)
        {
            throw new BrainException("brain execute refused the commands:\n" + string.Join('\n', problems));
        }

        return document;
    }

    /// <summary>What is wrong with <paramref name="document"/>, one line a problem; none for a good execute.</summary>
    public static IReadOnlyList<string> Problems(ExecuteDocument? document)
    {
        if (document is null)
        {
            return ["the execute is empty: send one JSON object on stdin"];
        }

        if (document.Commands is not { Count: > 0 } commands)
        {
            return ["commands is missing: give at least one command"];
        }

        var problems = new List<string>();
        for (var at = 0; at < commands.Count; at++)
        {
            if (string.IsNullOrWhiteSpace(commands[at]))
            {
                problems.Add($"command {at + 1} is empty");
            }
        }

        return problems;
    }

    /// <summary>
    /// The text the agent reads when the run <paramref name="ran"/> of <paramref name="executed"/> did not succeed: the
    /// command it ended on, its exit code, whether commands after it did not run, and the last of its output. A command
    /// that ended the chain with exit code 0 before the last, as <c>exit</c> does, says so.
    /// </summary>
    public static string Failed(CodeExecute executed, CodeExecuteRan ran)
    {
        var count = executed.Commands.Count;
        var text = new StringBuilder();
        var how = $"failed with exit code {ran.Exit}";
        if (ran.Exit == 0)
        {
            how = "ended the chain with exit code 0";
        }

        text.Append(CultureInfo.InvariantCulture, $"The user ran your commands {executed.Id} from brain code's window, in a terminal of the project, and command {ran.At} of {count} {how}:\n\n");
        text.Append(CultureInfo.InvariantCulture, $"```sh\n{executed.Commands[ran.At - 1]}\n```\n\n");
        if (ran.At < count)
        {
            text.Append("The commands after it did not run.\n\n");
        }

        var tail = (ran.Tail ?? string.Empty).TrimEnd();
        if (tail.Length == 0)
        {
            text.Append("It wrote no output.\n");
            return text.ToString();
        }

        text.Append(CultureInfo.InvariantCulture, $"The last of its output:\n\n```\n{tail}\n```\n");
        return text.ToString();
    }
}
