using System.Diagnostics;

namespace BrainInstaller;

/// <summary>One program the install builds: brain, or a plugin under <c>src/plugins</c>, its project and the folder it publishes to.</summary>
/// <param name="Stamped">True for brain: its folder carries the stamp of the source it was built from, which brain code reloads on.</param>
internal sealed record BuildTarget(string Name, string Project, string Output, bool Stamped);

/// <summary>Where one target's build stands: waiting, building, built or failed, how long it took and its last lines.</summary>
internal sealed record TargetView(string Name, string Project, string Output, string Status, double? Seconds, IReadOnlyList<string> Tail);

/// <summary>The build as the window shows it: whether it builds Native AOT, whether it runs now, and every target.</summary>
internal sealed record BuildView(bool Aot, bool Running, IReadOnlyList<TargetView> Targets);

/// <summary>
/// The build of brain and of every plugin: brain from <c>src/Brain</c> into <c>cache/publish</c>, and each folder of
/// <c>src/plugins</c> with a project of its own into <c>cache/plugins/&lt;folder&gt;</c>, so a new plugin builds with no
/// change here. Each publishes for this machine's runtime through <c>scripts/dotnet-guard.sh</c>, one after the other,
/// JIT or Native AOT. A build over the other kind empties the folder first, so nothing of the other stays; the folder
/// itself stays, for a server watching it. Brain's folder gets the stamp of the source it was built from, followed by
/// <c> aot</c> for an AOT build, once the publish is whole.
/// </summary>
internal sealed class Builds(string checkout, IMachine machine, TimeProvider time, Action changed)
{
    public const string Waiting = "waiting";
    public const string Building = "building";
    public const string Built = "built";
    public const string Failed = "failed";
    public const string StampFile = "source.stamp";
    private const string KindFile = "build.kind";
    private const string AotKind = "aot";
    private const string JitKind = "jit";
    private const int TailLines = 40;

    private readonly Lock gate = new();
    private readonly Dictionary<string, Progress> progress = new(StringComparer.Ordinal);
    private bool running;

    /// <summary>Brain, then every plugin under src/plugins that has a project, by folder name.</summary>
    public static IReadOnlyList<BuildTarget> Targets(string checkout)
    {
        var targets = new List<BuildTarget> { new("brain", Path.Combine("src", "Brain", "Brain.csproj"), Brain.CheckoutLayout.Publish, Stamped: true) };
        var plugins = Path.Combine(checkout, "src", "plugins");
        if (!Directory.Exists(plugins))
        {
            return targets;
        }

        foreach (var folder in Directory.EnumerateDirectories(plugins).Order(StringComparer.Ordinal))
        {
            var projects = Directory.GetFiles(folder, "*.csproj");
            if (projects.Length != 1)
            {
                continue;
            }

            var name = Path.GetFileName(folder);
            var project = Path.GetRelativePath(checkout, projects[0]);
            targets.Add(new BuildTarget(name, project, Path.Combine(Brain.CheckoutLayout.Plugins, name), Stamped: false));
        }

        return targets;
    }

    public bool Running
    {
        get
        {
            lock (gate)
            {
                return running;
            }
        }
    }

    public BuildView View(bool aot)
    {
        var views = new List<TargetView>();
        lock (gate)
        {
            foreach (var target in Targets(checkout))
            {
                if (!progress.TryGetValue(target.Name, out var seen))
                {
                    views.Add(new TargetView(target.Name, target.Project, target.Output, Waiting, null, []));
                    continue;
                }

                views.Add(new TargetView(target.Name, target.Project, target.Output, seen.Status, seen.Seconds, [.. seen.Tail]));
            }

            return new BuildView(aot, running, views);
        }
    }

    /// <summary>True once every target built in this run of the installer.</summary>
    public bool AllBuilt()
    {
        lock (gate)
        {
            return Targets(checkout).All(target => progress.TryGetValue(target.Name, out var seen) && seen.Status == Built);
        }
    }

    /// <summary>Builds every target, one after the other, and stops at the first that fails. Returns true when all built.</summary>
    // navarone: 0000251
    public async Task<bool> Run(bool aot, CancellationToken cancel)
    {
        var targets = Targets(checkout);
        lock (gate)
        {
            if (running)
            {
                throw new InstallerException("a build runs already");
            }

            running = true;
            progress.Clear();
            foreach (var target in targets)
            {
                progress[target.Name] = new Progress();
            }
        }

        changed();
        try
        {
            foreach (var target in targets)
            {
                if (!await Build(target, aot, cancel).ConfigureAwait(false))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            lock (gate)
            {
                running = false;
            }

            changed();
        }
    }

    private async Task<bool> Build(BuildTarget target, bool aot, CancellationToken cancel)
    {
        var seen = progress[target.Name];
        var started = time.GetTimestamp();
        Set(seen, Building, null);
        var output = Path.Combine(checkout, target.Output);
        var stamp = string.Empty;
        if (target.Stamped)
        {
            stamp = await Stamp(seen, cancel).ConfigureAwait(false);
            if (stamp.Length == 0)
            {
                Set(seen, Failed, time.GetElapsedTime(started).TotalSeconds);
                return false;
            }
        }

        Prepare(output, aot);
        var code = await machine.Run(Path.Combine(checkout, "scripts", "dotnet-guard.sh"), Publish(target, aot), checkout, NoVariables, line => Heard(seen, line), cancel).ConfigureAwait(false);
        var seconds = time.GetElapsedTime(started).TotalSeconds;
        if (code != 0)
        {
            Heard(seen, $"the build of {target.Name} failed with exit code {code}");
            Set(seen, Failed, seconds);
            return false;
        }

        Finish(target, output, aot, stamp);
        Set(seen, Built, seconds);
        return true;
    }

    private static readonly Dictionary<string, string> NoVariables = [];

    /// <summary>The stamp of brain's source as scripts/build.sh --stamp prints it, the one way it is taken; empty when it failed.</summary>
    private async Task<string> Stamp(Progress seen, CancellationToken cancel)
    {
        var printed = new List<string>();
        var code = await machine.Run(Path.Combine(checkout, "scripts", "build.sh"), ["--stamp"], checkout, NoVariables, printed.Add, cancel).ConfigureAwait(false);
        if (code != 0 || printed.Count == 0)
        {
            Heard(seen, "scripts/build.sh --stamp failed: " + string.Join(' ', printed));
            return string.Empty;
        }

        return printed[^1].Trim();
    }

    /// <summary>The publish of <paramref name="target"/> for this machine's runtime, JIT and framework-dependent or Native AOT and self-contained.</summary>
    // navarone: 0000258
    private static List<string> Publish(BuildTarget target, bool aot)
    {
        List<string> args = ["publish", target.Project, "-c", "Release", "-o", target.Output, "--use-current-runtime", "--nologo", "-tl:off"];
        if (aot)
        {
            args.AddRange(["--self-contained", "true", "-p:PublishAot=true"]);
            return args;
        }

        args.AddRange(["--self-contained", "false"]);
        return args;
    }

    /// <summary>Empties the output folder when it holds the other kind of build, and takes the stamp away until the build is whole.</summary>
    // navarone: 0000259
    private static void Prepare(string output, bool aot)
    {
        Directory.CreateDirectory(output);
        File.Delete(Path.Combine(output, StampFile));
        var kind = Path.Combine(output, KindFile);
        var wanted = aot ? AotKind : JitKind;
        if (File.Exists(kind) && File.ReadAllText(kind).Trim() == wanted)
        {
            return;
        }

        foreach (var entry in new DirectoryInfo(output).EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo folder)
            {
                folder.Delete(recursive: true);
                continue;
            }

            entry.Delete();
        }
    }

    /// <summary>Marks the folder's kind, drops the debug symbols of a native binary, which nothing reads, and writes brain's stamp last.</summary>
    // navarone: 0000260
    private static void Finish(BuildTarget target, string output, bool aot, string stamp)
    {
        File.WriteAllText(Path.Combine(output, KindFile), (aot ? AotKind : JitKind) + "\n");
        if (aot)
        {
            foreach (var symbols in Directory.GetFiles(output, "*.dbg"))
            {
                File.Delete(symbols);
            }
        }

        if (!target.Stamped)
        {
            return;
        }

        var written = stamp;
        if (aot)
        {
            written += " " + AotKind;
        }

        File.WriteAllText(Path.Combine(output, StampFile), written + "\n");
    }

    private void Heard(Progress seen, string line)
    {
        lock (gate)
        {
            seen.Tail.Enqueue(line);
            while (seen.Tail.Count > TailLines)
            {
                seen.Tail.Dequeue();
            }
        }

        changed();
    }

    private void Set(Progress seen, string status, double? seconds)
    {
        lock (gate)
        {
            seen.Status = status;
            seen.Seconds = seconds;
        }

        changed();
    }

    [DebuggerDisplay("{Status}")]
    private sealed class Progress
    {
        public string Status { get; set; } = Waiting;

        public double? Seconds { get; set; }

        public Queue<string> Tail { get; } = new();
    }
}
