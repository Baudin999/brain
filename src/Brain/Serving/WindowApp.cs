namespace Brain.Serving;

/// <summary>
/// The two windows brain serve opens, each an application of its own: brain ui's, for the daily work, and brain
/// maintenance's, for what is not. Each holds what differs between them: its name, the command that opens it, the page
/// it opens on, the file a restart hands its launch code in, and the flags brain serve takes to open it. There is at
/// most one window of each, and a window of one never closes one of the other.
/// </summary>
internal sealed class WindowApp
{
    public static readonly WindowApp Ui = new("ui", "brain ui", "brain's", "/", HandedLaunch.FileName, []);

    public static readonly WindowApp Maintenance = new(
        "maintenance", "brain maintenance", "brain maintenance's", "/maintenance", HandedLaunch.FileName + "-maintenance", ["--" + Commands.ServeCommand.MaintenanceFlag]);

    private WindowApp(string name, string command, string whose, string page, string handed, IReadOnlyList<string> serveFlags)
    {
        Name = name;
        Command = command;
        Whose = whose;
        Page = page;
        Handed = handed;
        ServeFlags = serveFlags;
    }

    /// <summary>Both windows, brain ui's first.</summary>
    public static IReadOnlyList<WindowApp> All { get; } = [Ui, Maintenance];

    /// <summary>The name <c>/api/window</c> takes in its <c>window</c> query.</summary>
    public string Name { get; }

    /// <summary>The command that opens it, which also names it in what that command prints.</summary>
    public string Command { get; }

    /// <summary>Whose window it is, as a sentence names it: brain's, or brain maintenance's.</summary>
    public string Whose { get; }

    /// <summary>The page it opens on, under brain serve's origin.</summary>
    public string Page { get; }

    /// <summary>The file in <c>cache/serve</c> a restart hands the successor its launch code in.</summary>
    public string Handed { get; }

    /// <summary>The flags brain serve takes to open this window in place of brain ui's.</summary>
    public IReadOnlyList<string> ServeFlags { get; }

    /// <summary>The window <paramref name="name"/> names, brain ui's for an empty one; null for a name no window has.</summary>
    public static WindowApp? Named(string name)
    {
        if (name.Length == 0)
        {
            return Ui;
        }

        return All.FirstOrDefault(app => app.Name == name);
    }
}
