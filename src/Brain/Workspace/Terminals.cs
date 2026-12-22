using System.Globalization;
using System.Net;
using System.Text;
using Brain.Windows;
using static Brain.Windows.WindowServer;
using static Brain.Serving.WebCalls;

namespace Brain.Workspace;

/// <summary>
/// The terminals of the opened project, each a <see cref="Terminal"/> by its number, as many as the window opens, and the
/// calls under <see cref="Calls"/> that open, type into, resize, listen to and close them. A terminal may open with a
/// chain of commands it runs first, which the page hands it at the user's click on commands an agent gave. They belong
/// to the project, not to a window: every window of the workspace may type into one and listen to it. A terminal stays
/// until it is closed, and every one ends with the server.
/// </summary>
/// <remarks>
/// A terminal runs a shell, so only the workspace's own page calls one. The workspace's server hands these calls on only
/// with the page's session, which only that page holds, and refuses a POST that names another origin. A POST must name
/// an origin, which a browser does, and a call the browser marks as coming from any other page, brain code's window on
/// another port of 127.0.0.1 among them, is refused. A terminal a call names that is not open answers 404.
/// </remarks>
internal sealed class Terminals(string root, Records records)
{
    public const string Calls = "/api/terminal/";

    /// <summary>The largest terminal a window may ask for, either way.</summary>
    private const int MaxSide = 1000;

    /// <summary>The window's event stream says it is alive this often, so the stream of a window that went away ends.</summary>
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    private readonly Lock gate = new();
    private readonly Dictionary<string, Terminal> open = new(StringComparer.Ordinal);
    private int last;

    /// <summary>Answers one call about the terminals, which the window's session made.</summary>
    // navarone: 0000281
    public void Answer(HttpListenerRequest request, HttpListenerResponse response, string path)
    {
        var site = request.Headers["Sec-Fetch-Site"];
        if (site is not null && site != "same-origin")
        {
            Refuse(response, HttpStatusCode.Forbidden, "a terminal answers only the workspace's own page");
            return;
        }

        try
        {
            if ((request.HttpMethod, path) == (Get, Calls + "output"))
            {
                Stream(request.QueryString["id"], response);
                return;
            }

            if (request.HttpMethod != Post || request.Headers["Origin"] is null)
            {
                Refuse(response, HttpStatusCode.NotFound, "no such call");
                return;
            }

            var call = Read(request, WorkspaceJson.Default.TerminalCall) ?? new TerminalCall(null, null, 0, 0);
            Posted(call, response, path);
        }
        catch (BrainException refusal) when (!refusal.IsFailure)
        {
            Refuse(response, HttpStatusCode.NotFound, refusal.Message);
        }
    }

    /// <summary>
    /// A POST, with what it names, nothing when its body is no call: open, which says the new terminal's number, or input,
    /// size and close, which say nothing.
    /// </summary>
    private void Posted(TerminalCall call, HttpListenerResponse response, string path)
    {
        switch (path[Calls.Length..])
        {
            case "open":
                Send(response, new TerminalOpened(Open(call.Columns, call.Rows, Commands(call.Commands))), WorkspaceJson.Default.TerminalOpened);
                return;
            case "input":
                Write(call.Id, call.Data);
                break;
            case "size":
                Resize(call.Id, call.Columns, call.Rows);
                break;
            case "close":
                Close(call.Id);
                break;
            default:
                Refuse(response, HttpStatusCode.NotFound, "no such call");
                return;
        }

        response.StatusCode = (int)HttpStatusCode.NoContent;
    }

    /// <summary>
    /// Starts a new terminal of <paramref name="columns"/> by <paramref name="rows"/>, which first runs
    /// <paramref name="commands"/> when there are any, and says its number.
    /// </summary>
    private string Open(int columns, int rows, IReadOnlyList<string> commands)
    {
        Fit(columns, rows);
        var terminal = records.Time("terminal.open", root, null, () => Terminal.Start(root, columns, rows, commands));
        lock (gate)
        {
            last++;
            var id = last.ToString(CultureInfo.InvariantCulture);
            open[id] = terminal;
            return id;
        }
    }

    private void Write(string? id, string? data)
    {
        if (string.IsNullOrEmpty(data))
        {
            return;
        }

        Find(id).Write(Encoding.UTF8.GetBytes(data));
    }

    private void Resize(string? id, int columns, int rows)
    {
        Fit(columns, rows);
        Find(id).Resize(columns, rows);
    }

    /// <summary>Ends a terminal and forgets it; one that is not open is closed already.</summary>
    private void Close(string? id)
    {
        Terminal? terminal;
        lock (gate)
        {
            if (id is null || !open.Remove(id, out terminal))
            {
                return;
            }
        }

        terminal.HangUp();
    }

    /// <summary>
    /// What the terminal says, as an event stream: what came before, then each piece as its shell writes it, until the
    /// shell ended, which the stream says, or the window went away.
    /// </summary>
    private void Stream(string? id, HttpListenerResponse response)
    {
        var terminal = Find(id);
        var listener = terminal.Listen();
        try
        {
            response.ContentType = "text/event-stream; charset=utf-8";
            response.SendChunked = true;
            Say(response, ": alive\n\n");
            while (true)
            {
                if (!listener.TryTake(out var said, Heartbeat))
                {
                    said = ": alive\n\n";
                }

                Say(response, said);
                if (said == Terminal.End)
                {
                    break;
                }
            }
        }
        catch (Exception gone) when (gone is HttpListenerException or IOException or ObjectDisposedException)
        {
            // The window went away; the stream ends with it, and the shell goes on.
        }
        finally
        {
            terminal.Leave(listener);
        }
    }

    /// <summary>Ends every terminal, as the server ends.</summary>
    public void EndAll()
    {
        List<Terminal> all;
        lock (gate)
        {
            all = [.. open.Values];
            open.Clear();
        }

        Parallel.ForEach(all, (terminal) => terminal.HangUp());
    }

    /// <summary>The commands a new terminal runs first, none when the call names none; refused when one is empty.</summary>
    private static List<string> Commands(IReadOnlyList<string?>? named)
    {
        var commands = new List<string>();
        foreach (var command in named ?? [])
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new BrainException("a terminal runs no empty command");
            }

            commands.Add(command);
        }

        return commands;
    }

    /// <summary>Refuses a size a terminal cannot have.</summary>
    private static void Fit(int columns, int rows)
    {
        if (columns is < 1 or > MaxSide || rows is < 1 or > MaxSide)
        {
            throw new BrainException($"a terminal is 1 to {MaxSide} columns by 1 to {MaxSide} rows");
        }
    }

    private Terminal Find(string? id)
    {
        lock (gate)
        {
            if (id is not null && open.TryGetValue(id, out var terminal))
            {
                return terminal;
            }
        }

        throw new BrainException($"no terminal {id} is open");
    }
}
