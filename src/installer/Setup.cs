using Brain.Installing;

namespace BrainInstaller;

/// <summary>A permission mode as the window offers it, with what it does.</summary>
internal sealed record ModeView(string Mode, string Meaning);

/// <summary>
/// The choices as the window shows them, each one made: the stored or preset choice, or else what this machine
/// suggests. <see cref="Asks"/> names each choice the user must still make himself before he can continue.
/// </summary>
internal sealed record ChoicesView(bool Development, IReadOnlyList<string> Parts, string Mode, string Data, bool? KeepClaudeMd, bool? KeepSettings, bool Aot, IReadOnlyList<string> Asks);

/// <summary>The settings section: the choices, what each can be, why brain cannot install when it cannot, and every change with its diff.</summary>
internal sealed record SettingsView(ChoicesView Choices, IReadOnlyList<ModeView> Modes, IReadOnlyList<string> Parts, string? Refusal, InstallPreview? Preview);

/// <summary>
/// Everything the window shows, from one query: whether this run publishes, what brain is, where the install stands and
/// what it said, the build, the settings and Gmail.
/// </summary>
internal sealed record InstallerView(
    bool Publish,
    string Checkout,
    string ChoicesFile,
    bool FirstInstall,
    IReadOnlyList<string> About,
    string Status,
    string? Problem,
    IReadOnlyList<string> Log,
    BuildView Build,
    SettingsView Settings,
    GmailView Gmail);

/// <summary>One command from the window: its name and its arguments.</summary>
internal sealed record InstallerCommand(string Name, IReadOnlyDictionary<string, string>? Args);

/// <summary>
/// One run of the installer: all its state and every command that changes it. The window draws <see cref="View"/> and
/// changes nothing but through <see cref="Execute"/>. The install itself builds brain and every plugin, makes every
/// change the settings show, registers each working Gmail connection, restarts a running window of this brain on the
/// new build and stores the choices in install.json. A publish runs it at once on the stored choices, unless one is
/// still the user's to make.
/// </summary>
internal sealed class Setup
{
    public const string Choosing = "choosing";
    public const string Installing = "installing";
    public const string Installed = "installed";
    public const string Failed = "failed";
    private const string ClaudeMd = "CLAUDE.md";
    private const string Settings = "settings.json";
    private const int LogLines = 400;

    private readonly Lock gate = new();
    private readonly Installation at;
    private readonly string userHome;
    private readonly string checkout;
    private readonly ChoicesFile file;
    private readonly bool publish;
    private readonly bool firstInstall;
    private readonly Builds builds;
    private readonly GmailConnections gmail;
    private readonly Registrations registrations;
    private readonly IMachine machine;
    private readonly List<string> log = [];
    private readonly Action changed;
    private InstallChoices choices;
    private InstallPreview? preview;
    private string? refusal;
    private string status = Choosing;
    private string? problem;
    private Task running = Task.CompletedTask;

    public Setup(Installation at, string userHome, string checkout, ChoicesFile file, InstallerOptions options, IMachine machine, GmailConnections gmail, TimeProvider time, Action changed)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(options);
        this.at = at;
        this.userHome = userHome;
        this.checkout = checkout;
        this.file = file;
        this.gmail = gmail;
        this.changed = changed;
        this.machine = machine;
        publish = options.Publish;
        firstInstall = !file.Exists;
        choices = file.Load().With(options.Presets);
        builds = new Builds(checkout, machine, time, changed);
        registrations = new Registrations(checkout, at.ClaudeHome, userHome, machine);
        gmail.Know(choices.Gmail ?? []);
        Plan();
    }

    /// <summary>True when the install can run without asking: every choice is made and brain can install here.</summary>
    public bool Answered
    {
        get
        {
            lock (gate)
            {
                return refusal is null && Asks().Count == 0;
            }
        }
    }

    /// <summary>The work a command started, which a test or a publish waits on.</summary>
    public Task Running
    {
        get
        {
            lock (gate)
            {
                return running;
            }
        }
    }

    public InstallerView View()
    {
        var gmailView = gmail.View();
        lock (gate)
        {
            var modes = PermissionModes.All.Select(each => new ModeView(each.Mode, each.Meaning)).ToList();
            var settings = new SettingsView(Chosen(), modes, InstallPlan.Parts, refusal, preview);
            return new InstallerView(publish, checkout, file.Path, firstInstall, InstallText.About, status, problem, [.. log], builds.View(Aot), settings, gmailView);
        }
    }

    /// <summary>Checks every connection once, so the window shows whether each works; nothing opens.</summary>
    public async Task CheckConnections(CancellationToken cancel)
    {
        foreach (var name in gmail.Names())
        {
            await gmail.Check(name, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs the command <paramref name="command"/> names. A command that waits on a build, a login or Google starts
    /// it and returns; the window hears on its event stream as it goes. A command the state does not allow now is refused.
    /// </summary>
    // navarone: 0000247
    public void Execute(InstallerCommand command, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(command);
        var args = command.Args ?? new Dictionary<string, string>();
        switch (command.Name)
        {
            case "choose":
                Choose(Arg(args, "field"), Arg(args, "value"));
                break;
            case "build":
                Start(() => Build(cancel));
                break;
            case "install":
                Admit();
                Start(() => Install(cancel));
                break;
            case "gmail-add":
                gmail.Add(Arg(args, "name"));
                break;
            case "gmail-console":
                gmail.OpenConsole(Arg(args, "step"));
                break;
            case "gmail-client":
                gmail.Client(Arg(args, "name"), Arg(args, "json"));
                break;
            case "gmail-login":
                Start(() => Connect(Arg(args, "name"), gmail.Login, cancel));
                break;
            case "gmail-fix":
                gmail.OpenFix(Arg(args, "name"));
                break;
            case "gmail-done":
                Start(() => Connect(Arg(args, "name"), gmail.Done, cancel));
                break;
            case "gmail-check":
                Start(() => Connect(Arg(args, "name"), gmail.Try, cancel));
                break;
            default:
                throw new InstallerException($"the installer has no command {command.Name}");
        }

        changed();
    }

    /// <summary>Builds, installs and registers on the stored choices, as a publish does, once every one of them is made.</summary>
    public void Publish(CancellationToken cancel)
    {
        if (!Answered)
        {
            Say("publish: some choice is still yours to make, so nothing runs until you press continue");
            return;
        }

        Start(() => Install(cancel));
    }

    private bool Aot => choices.Aot ?? true;

    private static string Arg(IReadOnlyDictionary<string, string> args, string name)
    {
        if (!args.TryGetValue(name, out var value) || value is null)
        {
            throw new InstallerException($"the command needs {name}");
        }

        return value;
    }

    /// <summary>Makes one choice; the settings' changes are worked out again for it.</summary>
    // navarone: 0000254
    // navarone: 0000267
    private void Choose(string field, string value)
    {
        lock (gate)
        {
            Idle();
            choices = field switch
            {
                "development" => choices with { Development = Bool(value) },
                "parts" => choices with { Parts = InstallerOptions.Parts(value) },
                "mode" => choices with { Mode = InstallerOptions.Mode(value) },
                "data" => choices with { Data = Data(value) },
                "keepClaudeMd" => choices with { KeepClaudeMd = Bool(value) },
                "keepSettings" => choices with { KeepSettings = Bool(value) },
                "aot" => choices with { Aot = Bool(value) },
                _ => throw new InstallerException($"there is no choice {field}"),
            };
        }

        Plan();
    }

    private static bool Bool(string value)
    {
        if (value is not ("true" or "false"))
        {
            throw new InstallerException($"{value} is neither true nor false");
        }

        return value == "true";
    }

    /// <summary>A data repo's folder, ~ at its start the user's home; a relative path is refused, as it would move with the shell.</summary>
    private string Data(string value)
    {
        var path = value.Trim();
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
        {
            path = Path.Combine(userHome, path.TrimStart('~').TrimStart('/'));
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new InstallerException($"{value} is not a full path; give one such as ~/brain or /home/you/brain");
        }

        return Path.GetFullPath(path);
    }

    /// <summary>The choices as made, each one not made yet taking what this machine suggests.</summary>
    private ChoicesView Chosen()
    {
        var parts = choices.Parts ?? InstallPlan.Parts;
        return new ChoicesView(choices.Development ?? false, parts, Mode(), Home(), choices.KeepClaudeMd, choices.KeepSettings, Aot, Asks());
    }

    private string Mode() => choices.Mode ?? Installer.OfferedMode(at);

    private string Home() => choices.Data ?? Brain.ProcessEnv.Home();

    /// <summary>The choices the user must still make: replace or keep a CLAUDE.md or settings.json of his own, the one the plan asks about.</summary>
    private List<string> Asks()
    {
        var asks = new List<string>();
        foreach (var change in preview?.Changes ?? [])
        {
            if (change.Loss is null)
            {
                continue;
            }

            var name = Path.GetFileName(change.Target);
            if (name == ClaudeMd && choices.KeepClaudeMd is null)
            {
                asks.Add("keepClaudeMd");
            }

            if (name == Settings && choices.KeepSettings is null)
            {
                asks.Add("keepSettings");
            }
        }

        return asks;
    }

    private InstallRequest Request()
    {
        var kept = new List<string>();
        if (choices.KeepClaudeMd == true)
        {
            kept.Add(ClaudeMd);
        }

        if (choices.KeepSettings == true)
        {
            kept.Add(Settings);
        }

        var parts = choices.Parts ?? InstallPlan.Parts;
        if (choices.Development != true || parts.Count == 0)
        {
            return new InstallRequest(Home(), Mode(), null, [], kept);
        }

        return new InstallRequest(Home(), Mode(), Path.Combine(checkout, "harness"), parts, kept);
    }

    /// <summary>Works out the settings' changes again, for the choices as they are now.</summary>
    private void Plan()
    {
        lock (gate)
        {
            refusal = Installer.Refusal(at);
            preview = new Installer(at, userHome, Request()).Preview();
        }

        changed();
    }

    /// <summary>Starts <paramref name="work"/> unless other work runs; a failure ends up as the problem the window shows.</summary>
    private void Start(Func<Task> work)
    {
        lock (gate)
        {
            if (!running.IsCompleted)
            {
                throw new InstallerException("the installer is busy; wait until it is done");
            }

            problem = null;
            running = Task.Run(async () =>
            {
                try
                {
                    await work().ConfigureAwait(false);
                }
                catch (Exception failed) when (failed is InstallerException or IOException or UnauthorizedAccessException or Brain.BrainException)
                {
                    lock (gate)
                    {
                        problem = failed.Message;
                    }

                    changed();
                }
            });
        }
    }

    private async Task Build(CancellationToken cancel)
    {
        Say(Aot ? "building   brain and its plugins with Native AOT" : "building   brain and its plugins, JIT");
        var built = await builds.Run(Aot, cancel).ConfigureAwait(false);
        if (!built)
        {
            throw new InstallerException("the build failed; its last lines say why");
        }
    }

    /// <summary>
    /// The install: the build, unless every target built in this run already, then every change the settings show,
    /// then each working connection registered, a running window of this brain restarted on the new build, and the
    /// choices stored.
    /// </summary>
    private async Task Install(CancellationToken cancel)
    {
        lock (gate)
        {
            status = Installing;
        }

        changed();
        try
        {
            if (!builds.AllBuilt())
            {
                await Build(cancel).ConfigureAwait(false);
            }

            Apply();
            await Register(cancel).ConfigureAwait(false);
            await Restart(cancel).ConfigureAwait(false);
            Store();
            Finish(Installed);
        }
        catch
        {
            Finish(Failed);
            throw;
        }
    }

    /// <summary>Refuses the install while brain cannot install here, or while a choice is still the user's to make.</summary>
    private void Admit()
    {
        lock (gate)
        {
            if (refusal is not null)
            {
                throw new InstallerException(refusal);
            }

            if (Asks().Count > 0)
            {
                throw new InstallerException("choose to replace or keep your own " + string.Join(" and ", Asks().Select(Named)) + " first");
            }
        }
    }

    private static string Named(string ask) => ask == "keepClaudeMd" ? ClaudeMd : Settings;

    private void Apply()
    {
        using var lines = new LineWriter(Say);
        if (!new Installer(at, userHome, Request()).Apply(lines))
        {
            throw new InstallerException("brain cannot install here; the log says why");
        }

        Plan();
    }

    /// <summary>Checks and registers every connection; one that does not work is not registered, and says why.</summary>
    private async Task Register(CancellationToken cancel)
    {
        foreach (var name in gmail.Names())
        {
            var check = await gmail.Check(name, cancel).ConfigureAwait(false);
            if (check.Health != Brain.Gmail.Health.Working)
            {
                Say($"skipped    gmail {name}: it does not work yet, so it is not registered: {check.Detail}");
                continue;
            }

            await RegisterOne(name, cancel).ConfigureAwait(false);
        }
    }

    private async Task RegisterOne(string name, CancellationToken cancel)
    {
        var registered = await registrations.Register(name, Home(), Say, cancel).ConfigureAwait(false);
        gmail.Registered(name, registered);
        if (!registered)
        {
            throw new InstallerException($"the registration of {name} failed; the log says why");
        }
    }

    /// <summary>
    /// Checks a connection through <paramref name="step"/>, and registers it once it works, when brain is built and
    /// installed; otherwise the install registers it.
    /// </summary>
    private async Task Connect(string name, Func<string, CancellationToken, Task> step, CancellationToken cancel)
    {
        await step(name, cancel).ConfigureAwait(false);
        if (!gmail.Works(name))
        {
            return;
        }

        Remember(name);
        if (!registrations.Ready(Home()))
        {
            Say($"gmail {name} works; the install registers it once brain is built and installed");
            return;
        }

        await RegisterOne(name, cancel).ConfigureAwait(false);
    }

    /// <summary>Asks a running window of this brain to restart on the new build; none running starts none.</summary>
    private async Task Restart(CancellationToken cancel)
    {
        var variables = new Dictionary<string, string> { ["BRAIN_HOME"] = Home() };
        var code = await machine.Run(Path.Combine(checkout, "bin", "brain"), ["ui", "--restart"], checkout, variables, Say, cancel).ConfigureAwait(false);
        if (code != 0)
        {
            Say("install: brain's window was not restarted, so it still runs the build from before this install.");
        }
    }

    private void Remember(string name)
    {
        lock (gate)
        {
            var names = (choices.Gmail ?? []).Append(name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            choices = choices with { Gmail = names };
        }
    }

    /// <summary>Stores every choice as made, the ones this machine suggested included, so the next install opens on them.</summary>
    private void Store()
    {
        InstallChoices stored;
        lock (gate)
        {
            var chosen = Chosen();
            var names = gmail.Names().Where(gmail.Works).Union(choices.Gmail ?? []).Order(StringComparer.Ordinal).ToList();
            stored = new InstallChoices
            {
                Development = chosen.Development,
                Parts = chosen.Parts,
                Mode = chosen.Mode,
                Data = chosen.Data,
                KeepClaudeMd = chosen.KeepClaudeMd,
                KeepSettings = chosen.KeepSettings,
                Aot = chosen.Aot,
                Gmail = names,
            };
            choices = stored;
        }

        file.Save(stored);
        Say("stored     every choice in " + file.Path);
    }

    private void Finish(string to)
    {
        lock (gate)
        {
            status = to;
        }

        changed();
    }

    /// <summary>A choice changed after an install: the window is back to choosing.</summary>
    private void Idle()
    {
        if (status is Installed or Failed)
        {
            status = Choosing;
        }
    }

    private void Say(string line)
    {
        lock (gate)
        {
            log.Add(line);
            if (log.Count > LogLines)
            {
                log.RemoveAt(0);
            }
        }

        changed();
    }
}
