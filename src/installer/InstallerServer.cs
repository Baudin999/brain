using System.Net;
using Brain.Serving;
using Brain.Windows;
using static Brain.Serving.WebCalls;
using static Brain.Windows.WindowServer;

namespace BrainInstaller;

/// <summary>
/// The installer's window on 127.0.0.1, a <see cref="WindowServer"/> like a workspace's: its page draws from the one
/// stylebook brain's windows share, and the plumbing, the launch code, the session, the host and origin checks and the
/// event stream, is theirs. The window asks one query, <c>GET /api/state</c>, for everything it shows, and changes the
/// install only through one call, <c>POST /api/command</c>, which <see cref="Setup.Execute"/> runs. Each change is
/// said on the event stream as <c>changed</c>, so the window asks again. It ends once its window is gone.
/// </summary>
internal sealed class InstallerServer
{
    public const string App = "brain-installer";
    public const string LogDir = "installer";

    private static readonly Dictionary<string, (string Resource, string Type)> Assets = WebAssets.With(
        ("/", "installer/index.html", WebAssets.Page),
        ("/installer.css", "installer/installer.css", WebAssets.Sheet),
        ("/installer.js", "installer/installer.js", WebAssets.Script));

    private readonly WindowServer window;
    private readonly WindowLog log;
    private Setup? setup;
    private CancellationToken stopping;

    /// <param name="state">The installer's own folder, where its window's key, launch files, browser profile and log go.</param>
    /// <param name="checkout">The checkout it installs from, which the window's title names.</param>
    /// <param name="openWindow">Opens the window on a launch URL.</param>
    // navarone: 0000253
    public InstallerServer(string state, string checkout, TextWriter err, Func<string, bool> openWindow, TimeProvider time, OmarchyTheme theme)
    {
        log = new WindowLog(state, LogDir, App, time);
        var records = new Records(log, time);
        var kind = new WindowKind(App, "brain's installer", LogDir, checkout, "brain", "Install brain", Assets, Own: typeof(InstallerServer).Assembly);
        window = new WindowServer(state, kind, err, openWindow, time, theme, records, Keyed, Api);
    }

    /// <summary>The install this window shows; set before it serves.</summary>
    public Setup Setup
    {
        set => setup = value;
    }

    public string Origin => window.Origin;

    /// <summary>Says on the window's event stream that the state changed, so it asks again.</summary>
    public void Changed() => window.Publish("event: changed\ndata: state\n\n");

    /// <summary>Opens the window and listens until <paramref name="stop"/>, or until the window is gone.</summary>
    public async Task Serve(CancellationToken stop)
    {
        log.Prune();
        stopping = stop;
        await window.Serve(stop).ConfigureAwait(false);
    }

    /// <summary>Answers one request, as the tests make them.</summary>
    public void Handle(HttpListenerContext context) => window.Handle(context);

    private static void Keyed(HttpListenerRequest request, HttpListenerResponse response, string path) =>
        Refuse(response, HttpStatusCode.NotFound, "no such call");

    private void Api(HttpListenerRequest request, HttpListenerResponse response, string path)
    {
        var current = setup ?? throw new InvalidOperationException("the installer serves before its setup is set");
        switch (request.HttpMethod, path)
        {
            case (Get, "/api/state"):
                Send(response, current.View(), InstallerJson.Default.InstallerView);
                break;
            case (Post, "/api/command") when request.Headers["Origin"] is not null:
                Command(request, response, current);
                break;
            default:
                Refuse(response, HttpStatusCode.NotFound, "no such call");
                break;
        }
    }

    /// <summary>Runs the window's command, and answers 409 with why when the installer refuses it now.</summary>
    private void Command(HttpListenerRequest request, HttpListenerResponse response, Setup current)
    {
        var command = Read(request, InstallerJson.Default.InstallerCommand);
        if (command is null || string.IsNullOrEmpty(command.Name))
        {
            Refuse(response, HttpStatusCode.BadRequest, "a command names itself");
            return;
        }

        try
        {
            current.Execute(command, stopping);
            response.StatusCode = (int)HttpStatusCode.NoContent;
        }
        catch (InstallerException refused)
        {
            Refuse(response, HttpStatusCode.Conflict, refused.Message);
        }
    }
}
