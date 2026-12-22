namespace Brain.Installing;

/// <summary>One change an install shows before it makes it: what it becomes in plain words, and the diff of every file it changes.</summary>
/// <param name="Loss">Set where what stands there is the user's own CLAUDE.md or settings.json, theirs to replace or keep: the choice, and what brain lacks when they keep it.</param>
internal sealed record PlannedChange(string Target, string Heading, IReadOnlyList<string> Diff, string? Loss);

/// <summary>
/// Everything an install would do, before it does it: each change with its diff, the targets already in place, the data
/// repo it creates, what happens to the embedding model, the notes on what it leaves out, and the last word before the
/// user says continue.
/// </summary>
internal sealed record InstallPreview(
    IReadOnlyList<PlannedChange> Changes,
    IReadOnlyList<string> InPlace,
    string? Data,
    IReadOnlyList<string> Model,
    IReadOnlyList<string> Notes,
    int Count,
    string Continue);

/// <summary>
/// The install the installer's window makes: <see cref="Preview"/> works out every change with its diff and touches
/// nothing; <see cref="Apply"/> makes them, keeping each CLAUDE.md or settings.json of the user's own the request keeps,
/// backing up whatever of the user's stood in the way and recording it for <c>brain uninstall</c>. Run again, it is the
/// update: it unpacks a bare binary's harness again and puts the links right, and each part linked to a checkout stays
/// linked there unless the request says where it goes.
/// </summary>
internal sealed class Installer(Installation at, string userHome, InstallRequest request)
{
    private const string AutoMode = "auto";
    private const string DefaultMode = "default";
    private const string Settings = "settings.json";
    private static readonly string[] Needed = ["git", "jq", "claude"];

    private readonly Manifest manifest = new(at.ManifestPath);
    private readonly string backup = at.NewBackupDir("pre-install");
    private int linked;
    private int written;
    private int backedUp;
    private int kept;

    /// <summary>Why brain cannot install into <paramref name="at"/>, naming every prerequisite that is missing; null when it can.</summary>
    public static string? Refusal(Installation at)
    {
        if (OperatingSystem.IsWindows())
        {
            return "brain runs on Linux, macOS and WSL, not on Windows itself. Install WSL and run brain and claude from there. Nothing was changed.";
        }

        var missing = new List<string>();
        foreach (var tool in Needed.Where(tool => !OnPath(at, tool)))
        {
            if (tool == "claude")
            {
                missing.Add("brain needs the claude CLI, Claude Code, and it is not on PATH. Get it from https://claude.com/claude-code");
                continue;
            }

            missing.Add($"brain needs {tool}, and it is not on PATH. Install it with your package manager.");
        }

        if (missing.Count == 0)
        {
            return null;
        }

        missing.Add($"{missing.Count} missing. Install them and open the installer again. Nothing was changed.");
        return string.Join('\n', missing);
    }

    /// <summary>
    /// The permission mode an install offers first: the one settings.json sets now, or default when it sets none Claude
    /// Code knows. Only on a reinstall can that be auto: a first install never offers auto first, which is the user's to pick.
    /// </summary>
    public static string OfferedMode(Installation at)
    {
        var settings = Path.Combine(at.ClaudeHome, Settings);
        var reinstall = new Manifest(at.ManifestPath).Lines().Any(line => line.Kind == Manifest.Made && line.Target == settings);
        var mode = SettingsFile.Mode(settings);
        if (mode is null || !PermissionModes.Known(mode))
        {
            return DefaultMode;
        }

        if (mode == AutoMode && !reinstall)
        {
            return DefaultMode;
        }

        return mode;
    }

    /// <summary>Every change the request would make, with its diff, in the order they are made. Nothing is touched.</summary>
    // navarone: 0000249
    public InstallPreview Preview()
    {
        var harness = Harness();
        var plan = Plan(harness);
        var changes = new List<PlannedChange>();
        foreach (var placement in plan.Placements)
        {
            var brains = placement.Unpacks || Brains(placement.Target, harness);
            string? loss = null;
            if (Owned(placement, brains))
            {
                loss = InstallText.ReplaceOrKeep(backup, placement.Loss!);
            }

            changes.Add(new PlannedChange(placement.Target, placement.Heading(brains), [.. placement.Diff()], loss));
        }

        string? data = null;
        if (plan.CreatesData)
        {
            data = $"new     {request.BrainHome}: your data repo, with graph/personal, graph/global and voices, made a git repo with git init";
        }

        var inPlace = plan.InPlace.Select(target => target.StartsWith(at.ClaudeHome + "/", StringComparison.Ordinal) ? target[(at.ClaudeHome.Length + 1)..] : target).ToList();
        var count = changes.Count(change => change.Loss is null || !Keeps(change.Target)) + (plan.CreatesData ? 1 : 0) + plan.Model.Changes;
        return new InstallPreview(changes, inPlace, data, [.. ModelLines(plan.Model)], plan.Notes, count, InstallText.Continue(count, backup, harness));
    }

    /// <summary>
    /// Makes every change, writing a line for each to <paramref name="output"/>, and ends with the count of each kind.
    /// Returns false, changing nothing, when brain cannot install here.
    /// </summary>
    // navarone: 0000250
    public bool Apply(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (Refusal(at) is { } refusal)
        {
            output.WriteLine(refusal);
            return false;
        }

        var harness = Harness();
        var plan = Plan(harness);
        if (plan.CreatesData)
        {
            DataRepo.Create(request.BrainHome);
            output.WriteLine("created    " + request.BrainHome);
        }

        RecordCreated(at.ManifestPath);
        foreach (var placement in plan.Placements)
        {
            Place(placement, harness, output);
        }

        var downloaded = Model(plan.Model, output);
        output.WriteLine($"install: {linked} linked, {written} written, {backedUp} backed up, {plan.InPlace.Count} already in place, {kept} kept, {downloaded} downloaded");
        if (!string.Equals(request.BrainHome, at.DefaultBrainHome, StringComparison.Ordinal))
        {
            output.WriteLine($"Your data repo is at {request.BrainHome}, not at {at.DefaultBrainHome}, so brain finds it only through BRAIN_HOME. brain's settings.json sets it for Claude Code; your shell profile needs: export BRAIN_HOME={request.BrainHome}");
        }

        output.WriteLine($"Undo it with brain uninstall. Run it before you remove brain's package: a package manager runs nothing per user, so it cannot take brain out of {at.ClaudeHome}.");
        return true;
    }

    /// <summary>
    /// The harness roots the request links into: with a harness named, its parts there and the rest to the installed
    /// one; with no parts named, each part where it links now; with none, every part to the installed harness.
    /// </summary>
    private HarnessChoice Harness()
    {
        var installed = HarnessRoot.Installed(at, request.BrainHome);
        if (request.Harness is { } dir)
        {
            return new HarnessChoice(installed, HarnessRoot.At(dir), request.Parts ?? InstallPlan.Parts);
        }

        if (request.Parts is null)
        {
            return HarnessChoice.Keeping(at.ClaudeHome, installed);
        }

        return new HarnessChoice(installed, null, []);
    }

    private InstallPlan Plan(HarnessChoice harness) => InstallPlan.Build(at, request.BrainHome, request.Mode, userHome, harness);

    /// <summary>True when what stands at the placement's target is the user's own, theirs to replace or keep.</summary>
    private static bool Owned(Placement placement, bool brains) => placement.Loss is not null && Tree.Exists(placement.Target) && !brains;

    /// <summary>True when the request keeps the user's own file at <paramref name="target"/>.</summary>
    private bool Keeps(string target) => request.Kept.Contains(Path.GetFileName(target), StringComparer.Ordinal);

    /// <summary>Makes one placement, unless it is the user's own and the request keeps it.</summary>
    private void Place(Placement placement, HarnessChoice harness, TextWriter output)
    {
        var brains = placement.Unpacks || Brains(placement.Target, harness);
        if (Owned(placement, brains) && Keeps(placement.Target))
        {
            output.WriteLine($"kept       {placement.Target} (yours)");
            kept++;
            return;
        }

        MoveAside(placement, brains, output);
        RecordCreated(placement.Target);
        placement.Make();
        manifest.Record(Manifest.Made, placement.Target, placement.Detail);
        if (placement.LinkTo is null)
        {
            output.WriteLine("wrote      " + placement.Target);
            written++;
            return;
        }

        output.WriteLine($"linked     {placement.Target} -> {placement.LinkTo}");
        linked++;
    }

    /// <summary>Each model file that moves or goes, and the download of the model the settings name, with the source of each file.</summary>
    private IEnumerable<string> ModelLines(ModelPlan model)
    {
        foreach (var move in model.Moves)
        {
            yield return $"move    {move.From} -> {move.To}: a model file from before each model had a directory of its own";
        }

        foreach (var path in model.Removals)
        {
            yield return $"remove  {path}: a file at the top of {at.ModelDirectory}, which holds only the models' directories now";
        }

        if (!model.Downloads)
        {
            yield break;
        }

        var directory = model.Profile.Directory(at.ModelDirectory);
        yield return $"new     {directory}: the embedding model search ranks by meaning with, {model.Profile.Name}, about {model.Profile.Megabytes} MB, each file checked against its pinned SHA-256, from";
        foreach (var file in model.Profile.Files)
        {
            yield return "        " + EmbeddingModel.Source(file, at.ModelMirror);
        }
    }

    /// <summary>
    /// Moves and removes the model files at the top of the model root, then downloads the model the settings name when the plan
    /// says so. Returns how many models it downloaded. The model root is recorded as downloaded once it holds a model,
    /// so uninstall removes every model in it.
    /// </summary>
    private int Model(ModelPlan model, TextWriter output)
    {
        foreach (var move in model.Moves)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(move.To)!);
            File.Move(move.From, move.To, overwrite: true);
            output.WriteLine($"moved      {move.From} -> {move.To}");
        }

        foreach (var path in model.Removals)
        {
            File.Delete(path);
            output.WriteLine("removed    " + path);
        }

        var directory = model.Profile.Directory(at.ModelDirectory);
        if (model.Moves.Count > 0 || (!model.Downloads && EmbeddingModel.In(model.Profile, directory)))
        {
            manifest.Record(Manifest.Made, at.ModelDirectory, Manifest.Downloaded);
        }

        if (!model.Downloads)
        {
            return 0;
        }

        RecordCreated(directory);
        if (EmbeddingModel.Download(model.Profile, at.ModelMirror, directory) is { } failure)
        {
            output.WriteLine($"install: {failure}; brain searches by keywords until an install downloads the model");
            return 0;
        }

        manifest.Record(Manifest.Made, at.ModelDirectory, Manifest.Downloaded);
        output.WriteLine($"downloaded {directory} ({model.Profile.Name})");
        return 1;
    }

    /// <summary>
    /// Clears the placement's target. What is brain's, such as a link brain made or the harness a bare binary unpacked,
    /// is deleted; anything else, an edit of what brain made included, moves into this install's backup directory and
    /// is recorded, so uninstall puts it back or names it. So a backup directory holds only what was the user's.
    /// </summary>
    // navarone: 0000257
    private void MoveAside(Placement placement, bool brains, TextWriter output)
    {
        var target = placement.Target;
        if (!Tree.Exists(target))
        {
            return;
        }

        if (brains)
        {
            Tree.Delete(target);
            return;
        }

        var saved = at.BackupOf(backup, target);
        manifest.Record(Manifest.Saved, target, saved);
        Tree.Move(target, saved);
        output.WriteLine($"backed up  {target} -> {saved}");
        backedUp++;
    }

    /// <summary>Records each directory above <paramref name="target"/> that does not exist yet, so uninstall removes the ones it leaves empty.</summary>
    private void RecordCreated(string target)
    {
        var missing = new List<string>();
        for (var dir = Path.GetDirectoryName(target); dir is not null && !Directory.Exists(dir); dir = Path.GetDirectoryName(dir))
        {
            missing.Add(dir);
        }

        missing.ForEach(dir => manifest.Record(Manifest.Made, dir, Manifest.Created));
    }

    /// <summary>
    /// True when brain made what stands at <paramref name="target"/> and nothing changed it since, so replacing it takes
    /// nothing of the user's. A link into a harness this install links to, the checkout or the data repo's harness is
    /// brain's too.
    /// </summary>
    private bool Brains(string target, HarnessChoice harness)
    {
        if (manifest.StillMade(target))
        {
            return true;
        }

        var source = Tree.LinkTarget(target);
        if (source is null)
        {
            return false;
        }

        if (harness.Holds(source))
        {
            return true;
        }

        if (at.Checkout is not null && source.StartsWith(at.Checkout + "/", StringComparison.Ordinal))
        {
            return true;
        }

        return source.StartsWith(Path.Combine(request.BrainHome, "harness") + "/", StringComparison.Ordinal);
    }

    private static bool OnPath(Installation at, string tool) =>
        at.SearchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(dir => File.Exists(Path.Combine(dir, tool)));
}
