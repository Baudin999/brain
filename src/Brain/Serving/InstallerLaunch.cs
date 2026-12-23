namespace Brain.Serving;

/// <summary>
/// The standalone installer, as the maintenance window starts it: the <c>install.sh</c> of the checkout this brain was
/// published from, run as <c>./install.sh</c> runs from that checkout, in the background, with its output appended to
/// the data repo's <c>cache/installer.log</c>. It stays a program of its own, since a first install has no brain yet and
/// its install restarts brain serve. A brain a package put on the machine has no checkout, and so no installer.
/// </summary>
internal sealed class InstallerLaunch(string? checkout, Action<string, string> run)
{
    public const string Script = "install.sh";
    private const string LogFile = "installer.log";

    /// <summary>The checkout whose install.sh starts the installer; null when this brain was not published from one.</summary>
    public string? Checkout { get; } = checkout;

    /// <summary>The installer of the checkout this binary was published from, started for real.</summary>
    public static InstallerLaunch Of() => new(ProcessEnv.Checkout(), Run);

    /// <summary>The log the installer's output goes to, in the data repo at <paramref name="home"/>.</summary>
    public static string Log(string home) => Path.Combine(home, Layout.CacheDir, LogFile);

    /// <summary>Starts the installer with its output in <paramref name="log"/>; throws a refusal when there is no checkout.</summary>
    public void Start(string log)
    {
        if (Checkout is null)
        {
            throw new BrainException("the installer runs from a checkout of brain, and this brain was not published from one; a package installs and updates it");
        }

        run(Path.Combine(Checkout, Script), log);
    }

    private static void Run(string script, string log) =>
        ServeProcess.Detached(log, Path.GetDirectoryName(script)!, script, [], "the installer");
}
