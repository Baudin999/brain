using Brain.Installing;

namespace BrainInstaller;

/// <summary>A permission mode as the window offers it, with what it does.</summary>
internal sealed record ModeView(string Mode, string Meaning);

/// <summary>
/// The choices as the window shows them, each one made: the stored or preset choice, or else what this machine
/// suggests. <see cref="Asks"/> names each choice the user must still make himself before he can continue.
/// </summary>
internal sealed record ChoicesView(bool Development, IReadOnlyList<string> Parts, string Mode, string Data, bool? KeepClaudeMd, bool? KeepSettings, bool Aot, IReadOnlyList<string> Asks);

/// <summary>A file of the user's own the install would replace: where it stands, and the choice that keeps or replaces it.</summary>
internal sealed record OwnView(string Target, string Name, string Field, bool? Kept);

/// <summary>
/// The settings section: the choices, what each can be, why brain cannot install when it cannot, every change with its
/// diff, and each file of the user's own among them with its choice.
/// </summary>
internal sealed record SettingsView(ChoicesView Choices, IReadOnlyList<ModeView> Modes, IReadOnlyList<string> Parts, string? Refusal, InstallPreview? Preview, IReadOnlyList<OwnView> Own);

/// <summary>
/// Everything the window shows, from one query: whether this run publishes, what brain is, where the install stands and
/// what it said, the build, the settings and Gmail.
/// </summary>
internal sealed record InstallerView(
    bool Publish,
    string Checkout,
    string ChoicesFile,
    IReadOnlyList<string> About,
    string Status,
    string? Problem,
    IReadOnlyList<string> Log,
    BuildView Build,
    SettingsView Settings,
    GmailView Gmail,
    string? ExportLine);

/// <summary>One command from the window: its name and its arguments.</summary>
internal sealed record InstallerCommand(string Name, IReadOnlyDictionary<string, string>? Args);

/// <summary>
/// One run of the installer: all its state and every command that changes it. The window draws <see cref="View"/> and
/// changes nothing but through <see cref="Execute"/>. Each choice and each Gmail connection's account and project is
/// stored in install.json the moment it is made, so an install that fails or is left keeps them. The install itself
/// builds brain and every plugin, makes every change the settings show, registers each working Gmail connection,
/// restarts a running window of this brain on the new build and stores the choices in install.json, the ones this
/// machine suggested included. A publish runs it at once on the stored choices, unless one is
/// still the user's to make.
/// </summary>
internal sealed class Setup
{
    public const string Choosing = "choosing";
    public const string Installing = "installing";
    public const string Installed = "installed";
    public const string Failed = "failed";
    private const int LogLines = 400;

    private readonly Lock gate = new();
    private readonly Installation at;
    private readonly string userHome;
    private readonly string checkout;
    private readonly ChoicesFile file;
    private readonly bool publish;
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
        choices = file.Load().With(options.Presets);
        builds = new Builds(checkout, machine, time, changed);
        registrations = new Registrations(checkout, at.ClaudeHome, userHome, machine);
        gmail.Know(choices.Gmail ?? []);
        Plan();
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
        var home = Home();
        var gmailView = gmail.View(name => registrations.IsRegistered(name, home));
        lock (gate)
        {
            var modes = PermissionModes.All.Select(each => new ModeView(each.Mode, each.Meaning)).ToList();
            var settings = new SettingsView(Chosen(), modes, InstallPlan.Parts, refusal, preview, Own());
            return new InstallerView(publish, checkout, file.Path, InstallText.About, status, problem, [.. log], builds.View(Aot), settings, gmailView, InstallText.ExportLine(home, at.DefaultBrainHome));
        }
    }

    /// <summary>Checks every connection once, so the window shows whether each works; nothing opens.</summary>
    public async Task CheckConnections(CancellationToken cancel)
    {
        foreach (var name in gmail.Names())
        {
            try
            {
                await gmail.Check(name, cancel).ConfigureAwait(false);
            }
            catch (InstallerException)
            {
                // A connection the user works on already, such as one being removed, is not checked now.
            }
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
                StartInstall(cancel);
                break;
            case "gmail-add":
                gmail.Add(Arg(args, "name"), Arg(args, "email"), Arg(args, "project"));
                Remember(Arg(args, "name"));
                break;
            case "gmail-account":
                ChangeAccount(Arg(args, "name"), Arg(args, "email"), Arg(args, "project"));
                break;
            case "gmail-console":
                gmail.OpenConsole(Arg(args, "name"), Arg(args, "page"));
                break;
            case "gmail-client":
                gmail.Client(Arg(args, "name"), Arg(args, "json"));
                break;
            case "gmail-client-id":
                gmail.Client(Arg(args, "name"), Arg(args, "id"), Arg(args, "secret"));
                break;
            case "gmail-login":
                StartConnect(Arg(args, "name"), gmail.Login, cancel);
                break;
            case "gmail-cancel":
                gmail.Cancel(Arg(args, "name"));
                break;
            case "gmail-fix":
                gmail.OpenFix(Arg(args, "name"));
                break;
            case "gmail-done":
                StartConnect(Arg(args, "name"), gmail.Done, cancel);
                break;
            case "gmail-check":
                StartConnect(Arg(args, "name"), gmail.Try, cancel);
                break;
            case "gmail-remove":
                StartRemove(Arg(args, "name"), args.GetValueOrDefault("sure") == "true", cancel);
                break;
            default:
                throw new InstallerException($"the installer has no command {command.Name}");
        }

        changed();
    }

    /// <summary>Builds, installs and registers on the stored choices, as a publish does, once every one of them is made.</summary>
    public void Publish(CancellationToken cancel)
    {
        try
        {
            StartInstall(cancel);
        }
        catch (InstallerException waiting)
        {
            Say($"publish: {waiting.Message}; nothing runs until you press continue");
        }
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

    /// <summary>
    /// Makes one choice, stores it, and works out the settings' changes again for it. While a build or an install runs,
    /// the choices it runs on stay as they are, so a choice is refused.
    /// </summary>
    private void Choose(string field, string value)
    {
        lock (gate)
        {
            RefuseWhileRunning("choose once it is done");
            Idle();
            choices = Choice.Make(choices, field, value, userHome);
            file.Save(choices);
        }

        Plan();
    }

    /// <summary>The choices as made, each one not made yet taking what this machine suggests.</summary>
    private ChoicesView Chosen()
    {
        var parts = choices.Parts ?? InstallPlan.Parts;
        return new ChoicesView(choices.Development ?? false, parts, Mode(), Home(), choices.KeepClaudeMd, choices.KeepSettings, Aot, Asks());
    }

    private string Mode() => choices.Mode ?? Installer.OfferedMode(at);

    private string Home() => choices.Data ?? Brain.ProcessEnv.Home();

    /// <summary>Each file of the user's own the plan would replace, with the choice that keeps or replaces it.</summary>
    private List<OwnView> Own()
    {
        var own = new List<OwnView>();
        foreach (var change in preview?.Changes ?? [])
        {
            if (change.Loss is null)
            {
                continue;
            }

            var name = Path.GetFileName(change.Target);
            foreach (var file in Choice.OwnFiles)
            {
                if (file.Name == name)
                {
                    own.Add(new OwnView(change.Target, file.Name, file.Field, file.Kept(choices)));
                }
            }
        }

        return own;
    }

    /// <summary>The choices the user must still make: replace or keep each file of his own the plan asks about.</summary>
    private List<string> Asks() => [.. Open().Select(file => file.Field)];

    /// <summary>Each file of the user's own he has not yet said to replace or keep.</summary>
    private List<OwnView> Open() => [.. Own().Where(file => file.Kept is null)];

    private InstallRequest Request()
    {
        var kept = new List<string>();
        foreach (var file in Choice.OwnFiles)
        {
            if (file.Kept(choices) == true)
            {
                kept.Add(file.Name);
            }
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

    /// <summary>
    /// Refuses while work runs. A Gmail login waiting on Google holds the installer for up to ten minutes, so the
    /// refusal then names it and the cancel that frees it; otherwise it says <paramref name="until"/>.
    /// </summary>
    private void RefuseWhileRunning(string until)
    {
        if (running.IsCompleted)
        {
            return;
        }

        if (gmail.LoginWaiting())
        {
            throw new InstallerException("the installer is busy: a Gmail login is waiting on Google. Finish it in your browser, or press \"Cancel the login\" in the Gmail section.");
        }

        throw new InstallerException($"the installer is busy; {until}");
    }

    /// <summary>Starts <paramref name="work"/> unless other work runs; a failure ends up as the problem the window shows.</summary>
    private void Start(Func<Task> work)
    {
        lock (gate)
        {
            RefuseWhileRunning("wait until it is done");
            problem = null;
            running = Task.Run(async () =>
            {
                try
                {
                    await work().ConfigureAwait(false);
                }
                catch (Exception failed) when (failed is InstallerException or IOException or UnauthorizedAccessException or Brain.BrainException)
                {
                    Fail(failed.Message);
                }
                catch (OperationCanceledException)
                {
                    Fail("the installer was stopped before it was done");
                }
            });
        }
    }

    private void Fail(string why)
    {
        lock (gate)
        {
            problem = why;
        }

        changed();
    }

    /// <summary>
    /// Admits the install and starts it in one step, so no choice slips in between: it is refused while brain cannot
    /// install here, while a choice is still the user's to make, or while other work runs. The changes it was admitted
    /// on are kept, so the install makes those or none.
    /// </summary>
    // navarone: 0000273
    private void StartInstall(CancellationToken cancel)
    {
        lock (gate)
        {
            if (refusal is not null)
            {
                throw new InstallerException(refusal);
            }

            var waiting = Open().Select(file => file.Name).ToList();
            if (waiting.Count > 0)
            {
                throw new InstallerException("choose to replace or keep your own " + string.Join(" and ", waiting) + " first");
            }

            var admitted = Shown(preview);
            Start(() => Install(admitted, cancel));
        }
    }

    /// <summary>Starts a Gmail step for the connection <paramref name="name"/>, read before it starts.</summary>
    private void StartConnect(string name, Func<string, CancellationToken, Task> step, CancellationToken cancel) =>
        Start(() => Connect(name, step, cancel));

    /// <summary>
    /// Every change a preview shows, as one text, to tell whether two previews show the same: each target with its
    /// heading, its diff and whether it is the user's own, the data repo and the model. The words around them name the
    /// backup folder by the time they were written, so they are left out.
    /// </summary>
    private static string Shown(InstallPreview? shown)
    {
        if (shown is null)
        {
            return string.Empty;
        }

        var text = new System.Text.StringBuilder();
        foreach (var change in shown.Changes)
        {
            text.AppendLine(change.Target);
            text.AppendLine(change.Heading);
            text.AppendLine(string.Join('\n', change.Diff));
            text.AppendLine(change.Loss is null ? "brain's" : "own");
        }

        text.AppendLine(shown.Data);
        text.AppendLine(string.Join('\n', shown.Model));
        return text.ToString();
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
    /// then the Gmail tokens moved out of their former directory, each working connection registered, a running window
    /// of this brain restarted on the new build, and the choices stored.
    /// </summary>
    private async Task Install(string admitted, CancellationToken cancel)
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

            Apply(admitted);
            foreach (var line in gmail.MoveFormer())
            {
                Say(line);
            }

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

    /// <summary>
    /// Makes every change the user continued on. When the changes moved since, such as a file of his that appeared
    /// during the build, it changes nothing and shows them again.
    /// </summary>
    private void Apply(string admitted)
    {
        Plan();
        lock (gate)
        {
            if (Shown(preview) != admitted)
            {
                throw new InstallerException("the changes moved since you pressed continue; look at them again, then press continue");
            }
        }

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

    /// <summary>
    /// Moves the connection <paramref name="name"/> to the Google account and Cloud project given, names each file that
    /// deleted, and stores the connection in install.json.
    /// </summary>
    private void ChangeAccount(string name, string email, string project)
    {
        var deleted = gmail.ChangeAccount(name, email, project);
        SayDeleted(name, deleted);
        Remember(name);
    }

    /// <summary>
    /// Starts removing the connection <paramref name="name"/>. One that holds anything the user gave beyond its name,
    /// address and project, a kept client, a login or a registration, is removed only when he is
    /// <paramref name="sure"/>; the view tells the window which ask first. The connection is claimed before anything is
    /// removed, so one the installer works on, such as one being checked, is refused whole.
    /// </summary>
    // navarone: 0000297
    private void StartRemove(string name, bool sure, CancellationToken cancel)
    {
        var account = GmailConnections.Named(name).Name;
        if (!gmail.Names().Contains(account))
        {
            throw new InstallerException($"there is no connection named {account}");
        }

        if (gmail.AsksFirst(account, registrations.IsRegistered(account, Home())) && !sure)
        {
            throw new InstallerException($"{account} holds a client, a login or a registration: confirm that you want to remove it");
        }

        gmail.Removing(account);
        try
        {
            Start(() => Remove(account, cancel));
        }
        catch (InstallerException)
        {
            gmail.Release(account);
            throw;
        }
    }

    /// <summary>
    /// Removes all of the claimed connection <paramref name="name"/>: its registrations with brain and Claude Code
    /// first, so a refused one leaves it whole and released, then its client and token, then its entry in install.json.
    /// </summary>
    private async Task Remove(string name, CancellationToken cancel)
    {
        var unregistered = false;
        try
        {
            unregistered = await registrations.Unregister(name, Home(), Say, cancel).ConfigureAwait(false);
        }
        finally
        {
            if (!unregistered)
            {
                gmail.Release(name);
            }
        }

        if (!unregistered)
        {
            throw new InstallerException($"{name} could not be unregistered, so it is kept whole; the log says why");
        }

        var deleted = gmail.Remove(name);
        SayDeleted(name, deleted);
        lock (gate)
        {
            var names = Remembered().Where(remembered => remembered != name);
            choices = choices with { Gmail = Connections(names) };
            file.Save(choices);
        }

        Say($"removed    gmail {name}: its registrations, its client and token, and its entry in {file.Path}");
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

    /// <summary>Stores the connection <paramref name="name"/> in install.json as it stands now, beside the choices made.</summary>
    private void Remember(string name)
    {
        var account = GmailConnections.Named(name).Name;
        lock (gate)
        {
            var names = Remembered().Append(account).Distinct(StringComparer.Ordinal);
            choices = choices with { Gmail = Connections(names) };
            file.Save(choices);
        }
    }

    /// <summary>Stores every choice as made, the ones this machine suggested included, so the next install opens on them.</summary>
    private void Store()
    {
        InstallChoices stored;
        lock (gate)
        {
            var chosen = Chosen();
            var names = gmail.Names().Where(gmail.Works).Union(Remembered(), StringComparer.Ordinal);
            stored = new InstallChoices
            {
                Development = chosen.Development,
                Parts = chosen.Parts,
                Mode = chosen.Mode,
                Data = chosen.Data,
                KeepClaudeMd = chosen.KeepClaudeMd,
                KeepSettings = chosen.KeepSettings,
                Aot = chosen.Aot,
                Gmail = Connections(names),
            };
            choices = stored;
        }

        file.Save(stored);
        Say("stored     every choice in " + file.Path);
    }

    /// <summary>The names of the connections install.json keeps.</summary>
    private IEnumerable<string> Remembered() => (choices.Gmail ?? []).Select(connection => connection.Name);

    /// <summary>The connections <paramref name="names"/> names, each as install.json keeps it, in the order of their names.</summary>
    private List<GmailChoice> Connections(IEnumerable<string> names) =>
        [.. names.Order(StringComparer.Ordinal).Select(gmail.Remembered)];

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

    /// <summary>Names each file of the connection <paramref name="name"/> that was deleted.</summary>
    private void SayDeleted(string name, IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            Say($"deleted    {path}: a client and login of gmail {name}");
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
