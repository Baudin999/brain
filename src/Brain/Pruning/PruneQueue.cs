using System.Globalization;

namespace Brain.Pruning;

/// <summary>
/// One scope's prune as it stands: when it last ran, the candidates still waiting in the order that run put them, how
/// many nodes the user's keeps hold out, how long a don't nag lasts in this scope, and why the last keep is not committed
/// when it is not.
/// </summary>
internal sealed record PruneState(string Scope, DateTimeOffset? Ran, IReadOnlyList<Candidate> Candidates, int KeptForNow, int NotNagged, int NagMonths, string? NotCommitted = null);

/// <summary>
/// The queue of one scope's prune. A run asks every algorithm for the scope's candidates and keeps their order in the
/// data repo's gitignored <c>cache/prune/&lt;scope&gt;/queue.txt</c>, so the user continues where he stopped; that is
/// working state, not a decision, and a lost cache only means prune runs again. A run ends every keep for now. The queue
/// shows each candidate of the last run that the algorithms still pick and no keep holds, so a node fixed since falls
/// out. A keep is the user's decision and is committed in the scope through <see cref="Keeps"/>.
/// </summary>
internal sealed class PruneQueue
{
    public const string CacheDir = "prune";
    private const string QueueFile = "queue.txt";
    private const string RefSeparator = ":";

    private readonly BrainEnv env;
    private readonly IReadOnlyList<IAlgorithm> algorithms;

    /// <summary>The queue of the scope <paramref name="scope"/>: personal, global or a project in projects.tsv.</summary>
    public PruneQueue(BrainEnv env, string scope, IReadOnlyList<IAlgorithm> algorithms)
    {
        this.env = env;
        this.algorithms = algorithms;
        Place = ScopePlaces.Named(env, scope, ScopePlaces.Prune);
    }

    public ScopePlace Place { get; }

    /// <summary>Where the scope's working state is kept: the queue's order and what was said about each candidate.</summary>
    public string Cache => Path.Combine(env.Home, Layout.CacheDir, CacheDir, Place.Name);

    /// <summary>The ref of the scope's node <paramref name="slug"/>, as the window opens it from any directory.</summary>
    public string RefOf(string slug) => Place.Name + RefSeparator + slug;

    /// <summary>The queue as it stands; with no run yet, it has no candidates and no day it ran.</summary>
    public PruneState Now(string? notCommitted = null)
    {
        var keeps = Holding();
        var forNow = keeps.Count(keep => keep.Mode == PruneKeep.ForNow);
        var notNagged = keeps.Count(keep => keep.Mode == PruneKeep.DontNag);
        if (ReadQueue() is not { } queue)
        {
            return new PruneState(Place.Name, null, [], forNow, notNagged, Keeps.NagMonths(Place), notCommitted);
        }

        var found = Find().ToDictionary(candidate => candidate.Node.Slug, StringComparer.Ordinal);
        var kept = keeps.Select(keep => keep.Slug).ToHashSet(StringComparer.Ordinal);
        var waiting = new List<Candidate>();
        foreach (var slug in queue.Slugs)
        {
            if (kept.Contains(slug))
            {
                continue;
            }

            if (found.TryGetValue(slug, out var candidate))
            {
                waiting.Add(candidate);
            }
        }

        return new PruneState(Place.Name, queue.Ran, waiting, forNow, notNagged, Keeps.NagMonths(Place), notCommitted);
    }

    /// <summary>
    /// Runs prune again: every keep for now ends, and so does every don't nag whose day came, and the queue is every
    /// candidate the algorithms pick now. A change to the keeps is committed.
    /// </summary>
    public PruneState Run(DateTimeOffset now)
    {
        var keeps = Keeps.Read(Place);
        var lasting = keeps.Where(keep => keep.Mode == PruneKeep.DontNag && keep.Holds(env.Today)).ToList();
        string? notCommitted = null;
        if (lasting.Count != keeps.Count)
        {
            notCommitted = Keeps.Save(Place, lasting, $"prune {Place.Name} ran again: its keeps for now end");
        }

        var slugs = Find().Select(candidate => candidate.Node.Slug);
        Directory.CreateDirectory(Cache);
        var lines = slugs.Prepend(now.ToString("O", CultureInfo.InvariantCulture));
        AtomicFile.Write(Path.Combine(Cache, QueueFile), string.Join(NodeSyntax.NewLine, lines) + NodeSyntax.NewLine);
        return Now(notCommitted);
    }

    /// <summary>
    /// Keeps the candidate <paramref name="slug"/> in <paramref name="mode"/>, for now or don't nag for the scope's
    /// months, in place of any keep it had, and commits the keeps.
    /// </summary>
    // navarone: 0000342
    public PruneState Keep(string slug, string mode)
    {
        if (!PruneKeep.IsMode(mode))
        {
            throw new BrainException($"a keep is {PruneKeep.ForNow} or {PruneKeep.DontNag}");
        }

        if (Picked(slug) is null)
        {
            throw new BrainException($"{RefOf(slug)} is no candidate of prune");
        }

        var until = mode == PruneKeep.DontNag ? env.Today.AddMonths(Keeps.NagMonths(Place)) : (DateOnly?)null;
        var kept = new PruneKeep(slug, mode, env.Today, until);
        var keeps = Keeps.Read(Place).Where(keep => keep.Slug != slug).ToList();
        keeps.Add(kept);
        var message = until is { } day
            ? $"prune: keep {RefOf(slug)}, don't nag until {day.ToString(FieldNames.DateFormat, CultureInfo.InvariantCulture)}"
            : $"prune: keep {RefOf(slug)} for now";
        var notCommitted = Keeps.Save(Place, keeps, message);
        return Now(notCommitted);
    }

    /// <summary>The candidate <paramref name="slug"/> as the algorithms pick it now, or null when none does.</summary>
    public Candidate? Picked(string slug) => Find().FirstOrDefault(candidate => candidate.Node.Slug == slug);

    /// <summary>The scope's node <paramref name="slug"/> as it is on disk now, or null when there is none.</summary>
    public Node? Node(string slug) => NodeStore.Current(Graph(), slug);

    private List<PruneKeep> Holding() => [.. Keeps.Read(Place).Where(keep => keep.Holds(env.Today))];

    private IReadOnlyList<Candidate> Find() => Algorithms.Run([.. NodeStore.All(Graph())], algorithms);

    private Scope Graph() =>
        Place.Kind == ScopeNames.Project
            ? ScopeResolver.ForRepo(env.Home, Place.Name, Place.Repo)
            : ScopeResolver.BrainScope(env.Home, Place.Name);

    /// <summary>The last run's day and its candidates' order, or null when prune never ran for the scope.</summary>
    private (DateTimeOffset Ran, IReadOnlyList<string> Slugs)? ReadQueue()
    {
        var path = Path.Combine(Cache, QueueFile);
        if (!File.Exists(path))
        {
            return null;
        }

        var lines = File.ReadAllLines(path);
        if (lines.Length == 0 || !DateTimeOffset.TryParse(lines[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ran))
        {
            return null;
        }

        return (ran, [.. lines.Skip(1).Where(Slugs.IsValid)]);
    }
}
