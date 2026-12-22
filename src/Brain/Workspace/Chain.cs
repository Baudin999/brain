using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Brain.Workspace;

/// <summary>How a chain of commands ended: the command it ended on, numbered from 1, its exit code, and the last of its output.</summary>
internal sealed record ChainEnd(int At, int Exit, string Tail);

/// <summary>
/// A chain of commands a terminal runs before its shell is the user's: a login bash runs them one at a time, each as
/// bash reads a line the user typed, stops at the first that exits other than 0, and then execs a new login shell for
/// the user. That shell runs the login profile again and keeps the folder and the exported variables the commands left,
/// not their plain shell variables, functions or aliases. A command that ends the runner itself, as <c>exit</c> or
/// <c>exec</c> does, ends the chain at that command, and no new shell starts. Before each command it says the command's
/// number, and once the chain ends its last command's number and exit code, each as an escape sequence the terminal
/// draws nothing of, carrying a mark of the chain's own, so output that only looks like one is not taken for it. The
/// watch reads those out of what the terminal says and keeps the output of the command that runs, so the chain's end
/// carries the last of it, its escapes left out.
/// </summary>
internal sealed partial class Chain
{
    /// <summary>The variable the mark reaches the runner in; the runner takes it out before any command runs.</summary>
    public const string MarkVariable = "BRAIN_EXECUTE_MARK";

    /// <summary>The most of a command's output kept, its last bytes.</summary>
    private const int KeptBytes = 64 * 1024;

    /// <summary>The most lines of a command's output its end carries, its last ones.</summary>
    private const int TailLines = 40;

    /// <summary>The most a sequence of the chain's may hold past its start, so output that only starts like one is let go.</summary>
    private const int SequenceLength = 64;

    private const byte Bell = 0x07;

    /// <summary>
    /// The runner, bash's script: its names start with __brain_ so a command's own variables do not meet them. A trap on
    /// SIGINT keeps it alive when Ctrl+C stops a command, which then exits 130 and ends the chain; the command itself
    /// runs with SIGINT as it always is.
    /// </summary>
    private const string Runner = """
        __brain_mark=$BRAIN_EXECUTE_MARK
        unset BRAIN_EXECUTE_MARK
        trap ':' INT
        __brain_at=0
        __brain_status=0
        for __brain_command in "$@"; do
          __brain_at=$((__brain_at + 1))
          printf '\033[1m$ %s\033[0m\n' "$__brain_command"
          printf '\033]7770;%s;run;%d\007' "$__brain_mark" "$__brain_at"
          eval "$__brain_command"
          __brain_status=$?
          if [ "$__brain_status" -ne 0 ]; then
            break
          fi
        done
        printf '\033]7770;%s;end;%d;%d\007' "$__brain_mark" "$__brain_at" "$__brain_status"
        if [ "$__brain_status" -ne 0 ]; then
          printf '\n\033[1mcommand %d of %d exited %d, so the chain stopped\033[0m\n' "$__brain_at" "$#" "$__brain_status"
        fi
        trap - INT
        unset __brain_mark __brain_at __brain_status __brain_command
        exec bash -l
        """;

    private readonly byte[] start;
    private readonly List<byte> pending = [];
    private readonly List<byte> output = [];
    private int at;

    private Chain(string mark)
    {
        Mark = mark;
        start = Encoding.ASCII.GetBytes("\u001b]7770;" + mark + ";");
    }

    /// <summary>The chain's own mark, which only its runner is told.</summary>
    public string Mark { get; }

    /// <summary>How the chain ended, once it did; null while it runs.</summary>
    public ChainEnd? End { get; private set; }

    /// <summary>A chain with a fresh mark of its own.</summary>
    public static Chain Fresh() => new(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));

    /// <summary>What starts a login bash that runs <paramref name="commands"/>, then the user's login shell.</summary>
    public static IReadOnlyList<string> Argv(IReadOnlyList<string> commands) => ["bash", "-l", "-c", Runner, "brain-execute", .. commands];

    /// <summary>
    /// Reads <paramref name="bytes"/>, the next the terminal said, and gives the chain's end when they hold it; null
    /// while it runs, and for anything said once it ended.
    /// </summary>
    // navarone: 0000289
    public ChainEnd? Read(ReadOnlySpan<byte> bytes)
    {
        if (End is not null)
        {
            return null;
        }

        pending.AddRange(bytes);
        var whole = true;
        while (End is null && whole)
        {
            whole = Next();
        }

        return End;
    }

    /// <summary>
    /// The chain's end when its shell ended, with <paramref name="exit"/>, before the chain said it ended, as a command
    /// that exits the shell does; null when the chain ended already.
    /// </summary>
    public ChainEnd? Lost(int exit)
    {
        if (End is not null)
        {
            return null;
        }

        End = new ChainEnd(Math.Max(at, 1), exit, Tail());
        return End;
    }

    /// <summary>
    /// Reads one sequence of the chain's out of what is pending, with what comes before it as output; false when no whole
    /// one is pending, keeping what may be the start of one.
    /// </summary>
    private bool Next()
    {
        var found = CollectionsMarshal.AsSpan(pending).IndexOf(start);
        if (found < 0)
        {
            var kept = Partial();
            Keep(pending.Count - kept);
            return false;
        }

        Keep(found);
        var bell = pending.IndexOf(Bell, start.Length);
        if (bell < 0)
        {
            LetGoWhenTooLong();
            return false;
        }

        var said = Encoding.ASCII.GetString([.. pending.GetRange(start.Length, bell - start.Length)]);
        pending.RemoveRange(0, bell + 1);
        Heard(said);
        return true;
    }

    /// <summary>A sequence that started but holds no bell long past its start is output that only looked like one.</summary>
    private void LetGoWhenTooLong()
    {
        if (pending.Count - start.Length <= SequenceLength)
        {
            return;
        }

        Keep(start.Length);
    }

    /// <summary>
    /// What a sequence of the chain's says: a command starts, or the chain ended. Only the runner knows the mark, so its
    /// numbers are its own; one that is no number reads as -1.
    /// </summary>
    private void Heard(string said)
    {
        var parts = said.Split(';');
        if (parts is ["run", var number])
        {
            at = Number(number);
            output.Clear();
            return;
        }

        if (parts is ["end", var last, var code])
        {
            at = Number(last);
            End = new ChainEnd(Math.Max(at, 1), Number(code), Tail());
        }
    }

    private static int Number(string text)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        return -1;
    }

    /// <summary>Moves the first <paramref name="count"/> pending bytes to the output, keeping only its last bytes.</summary>
    private void Keep(int count)
    {
        output.AddRange(pending.GetRange(0, count));
        pending.RemoveRange(0, count);
        if (output.Count > KeptBytes)
        {
            output.RemoveRange(0, output.Count - KeptBytes);
        }
    }

    /// <summary>How many of the last pending bytes are the start of a sequence of the chain's.</summary>
    private int Partial()
    {
        var said = CollectionsMarshal.AsSpan(pending);
        for (var length = Math.Min(start.Length - 1, pending.Count); length > 0; length--)
        {
            if (said[^length..].SequenceEqual(start.AsSpan(0, length)))
            {
                return length;
            }
        }

        return 0;
    }

    /// <summary>The last lines of the command's output as text, its escapes left out and each line as it was left drawn.</summary>
    private string Tail()
    {
        var text = Encoding.UTF8.GetString([.. output]);
        text = Escapes().Replace(text, string.Empty);
        var lines = new List<string>();
        foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            lines.Add(Drawn(line));
        }

        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join('\n', lines.TakeLast(TailLines));
    }

    /// <summary>A line as the terminal left it: what came after its last carriage return, which drew over the rest.</summary>
    private static string Drawn(string line)
    {
        var back = line.LastIndexOf('\r');
        if (back < 0)
        {
            return line;
        }

        return line[(back + 1)..];
    }

    /// <summary>A terminal's escape sequences and the control characters it draws nothing of, but the tab.</summary>
    [GeneratedRegex(@"\x1b\[[0-?]*[ -/]*[@-~]|\x1b\][^\x07\x1b]*(\x07|\x1b\\)?|\x1b[()*+#].|\x1b[^\[\]]|[\x00-\x08\x0b\x0c\x0e-\x1a\x1c-\x1f\x7f]", RegexOptions.CultureInvariant)]
    private static partial Regex Escapes();
}
