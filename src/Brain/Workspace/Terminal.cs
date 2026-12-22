using System.Collections;
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Brain.Workspace;

/// <summary>
/// One shell of the opened project: <c>bash -l</c> on a terminal of its own, started in the project's folder, which may
/// first run a <see cref="Chain"/> of commands. A thread reads what the shell writes and says it, as an event of base64,
/// to every window that listens, after the last <see cref="Backlog"/> bytes of it, so a window that listens late still
/// sees the prompt. Once a chain ended it says how, as a chain event, to every window that listens and to each that
/// listens later. Hanging up ends the shell, and a shell that is still there a moment later is killed.
/// </summary>
internal sealed class Terminal
{
    /// <summary>The most a window that listens late is told of what came before.</summary>
    public const int Backlog = 64 * 1024;

    /// <summary>What a listener takes once the shell ended: the stream says ended and stops.</summary>
    public const string End = "event: ended\ndata: \n\n";

    private const int Chunk = 16 * 1024;

    /// <summary>How long a shell that was hung up on has to end before it is killed.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    private readonly SafeFileHandle master;
    private readonly int pid;
    private readonly Lock gate = new();
    private readonly Queue<byte[]> kept = new();
    private readonly List<BlockingCollection<string>> listeners = [];
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Chain? chain;
    private string? chained;
    private int keptBytes;

    private Terminal(SafeFileHandle master, int pid, Chain? chain)
    {
        this.master = master;
        this.pid = pid;
        this.chain = chain;
    }

    /// <summary>
    /// Starts a login shell in <paramref name="folder"/> on a terminal of <paramref name="columns"/> by <paramref name="rows"/>,
    /// which first runs <paramref name="commands"/> as a chain when there are any.
    /// </summary>
    // navarone: 0000290
    public static Terminal Start(string folder, int columns, int rows, IReadOnlyList<string> commands)
    {
        var environment = Environment(folder);
        IReadOnlyList<string> argv = ["bash", "-l"];
        Chain? chain = null;
        if (commands.Count > 0)
        {
            chain = Chain.Fresh();
            argv = Chain.Argv(commands);
            environment.Add(Chain.MarkVariable + "=" + chain.Mark);
        }

        var (master, pid) = Pty.Start(argv, folder, environment, columns, rows);
        var terminal = new Terminal(master, pid, chain);
        var reader = new Thread(terminal.Read) { IsBackground = true, Name = "terminal " + pid };
        reader.Start();
        return terminal;
    }

    /// <summary>Types <paramref name="bytes"/> into the shell, as keys and a paste do; keys for a shell that ended go nowhere.</summary>
    public void Write(byte[] bytes)
    {
        try
        {
            Pty.Write(master, bytes);
        }
        catch (ObjectDisposedException)
        {
            // The shell ended as the keys came.
        }
    }

    /// <summary>Tells the shell its terminal's new size; a shell that ended has none.</summary>
    public void Resize(int columns, int rows)
    {
        try
        {
            Pty.Resize(master, columns, rows);
        }
        catch (ObjectDisposedException)
        {
            // The shell ended as the window resized.
        }
    }

    /// <summary>A new listener, which takes what came before first; one that listens to a shell that ended takes only that.</summary>
    public BlockingCollection<string> Listen()
    {
        var listener = new BlockingCollection<string>();
        lock (gate)
        {
            if (keptBytes > 0)
            {
                listener.Add(Output([.. kept.SelectMany((chunk) => chunk)]));
            }

            if (chained is not null)
            {
                listener.Add(chained);
            }

            if (ended.Task.IsCompleted)
            {
                listener.Add(End);
            }
            else
            {
                listeners.Add(listener);
            }
        }

        return listener;
    }

    public void Leave(BlockingCollection<string> listener)
    {
        lock (gate)
        {
            listeners.Remove(listener);
        }

        listener.Dispose();
    }

    /// <summary>Hangs up on the shell, and kills it when it has not ended once the grace is over.</summary>
    public void HangUp()
    {
        if (ended.Task.IsCompleted)
        {
            return;
        }

        Pty.HangUp(pid);
        if (!ended.Task.Wait(Grace))
        {
            Pty.End(pid);
        }
    }

    /// <summary>
    /// The environment the shell starts with: the server's, in <paramref name="folder"/>, with a terminal that draws 256
    /// colours and more.
    /// </summary>
    private static List<string> Environment(string folder)
    {
        var variables = new List<string>();
        foreach (DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
        {
            var name = (string)entry.Key;
            if (name is "TERM" or "COLORTERM" or "PWD" or "OLDPWD")
            {
                continue;
            }

            variables.Add(name + "=" + entry.Value);
        }

        variables.Add("PWD=" + folder);
        variables.Add("TERM=xterm-256color");
        variables.Add("COLORTERM=truecolor");
        return variables;
    }

    private static string Output(byte[] bytes) => "event: output\ndata: " + Convert.ToBase64String(bytes) + "\n\n";

    /// <summary>
    /// Reads what the shell writes until its side of the terminal closes, then reaps it; a chain that had not ended
    /// ends with the shell's exit code.
    /// </summary>
    private void Read()
    {
        var buffer = new byte[Chunk];
        var read = Pty.Read(master, buffer);
        while (read > 0)
        {
            Publish(buffer[..read]);
            read = Pty.Read(master, buffer);
        }

        var exit = Pty.Wait(pid);
        Chained(chain?.Lost(exit));
        Finish();
    }

    private void Publish(byte[] bytes)
    {
        PublishOutput(bytes);
        Chained(chain?.Read(bytes));
    }

    /// <summary>Says how the chain ended, once it did, to every window that listens now and to each that listens later.</summary>
    private void Chained(ChainEnd? end)
    {
        if (end is null)
        {
            return;
        }

        var said = "event: chain\ndata: " + JsonSerializer.Serialize(end, WorkspaceJson.Default.ChainEnd) + "\n\n";
        lock (gate)
        {
            chained = said;
            foreach (var listener in listeners)
            {
                listener.Add(said);
            }
        }
    }

    private void PublishOutput(byte[] bytes)
    {
        var said = Output(bytes);
        lock (gate)
        {
            kept.Enqueue(bytes);
            keptBytes += bytes.Length;
            while (keptBytes > Backlog)
            {
                keptBytes -= kept.Dequeue().Length;
            }

            foreach (var listener in listeners)
            {
                listener.Add(said);
            }
        }
    }

    private void Finish()
    {
        lock (gate)
        {
            ended.TrySetResult();
            foreach (var listener in listeners)
            {
                listener.Add(End);
            }

            listeners.Clear();
        }

        master.Dispose();
    }
}
