using Brain.Pruning;

namespace Brain.Tests;

/// <summary>
/// Prune's queue of one scope, without the window: the algorithms are plugins whose candidates come in their order,
/// NoWhy picks every node without a why, information before ideas and the oldest first, and the user's keeps are
/// committed in the scope. A keep for now lasts until prune runs again; a don't nag lasts the months its scope sets, 3
/// for a project, 6 for global and 12 for personal, and then the node comes back.
/// </summary>
public sealed class PruneTests : IDisposable
{
    private readonly TempBrain brain = new();

    public void Dispose() => brain.Dispose();

    [Fact]
    public void NoWhyPicksInformationBeforeIdeasTheOldestFirstAndLeavesANodeWithAWhy()
    {
        brain.Ok("add", "--subjects", "test", "global", "tea", "Tea is brewed hot", "--kind", "information", "--why", "Cold tea is bitter.");
        brain.Date = TempBrain.Today.AddDays(2);
        brain.Ok("add", "--subjects", "test", "global", "kettle", "The kettle whistles", "--kind", "idea");
        brain.WriteNode("global", "cups", "kind: information\nsubjects: [test]\nborn: 2026-10-04\n", "Cups hold tea");
        brain.WriteNode("global", "pot", "kind: information\nsubjects: [test]\nborn: 2026-09-01\n", "A pot holds more");

        var state = Queue("global").Run(DateTimeOffset.UnixEpoch);

        Assert.Equal(["pot", "cups", "kettle"], state.Candidates.Select(candidate => candidate.Node.Slug));
        Assert.Equal([NoWhy.Information, NoWhy.Information, NoWhy.Idea], state.Candidates.Select(candidate => candidate.Reason));
        Assert.All(state.Candidates, candidate => Assert.Equal("no why", candidate.Algorithm));
        Assert.Equal("It has no why.", NoWhy.Information);
        Assert.Equal("An idea without a why, which may be a fact in disguise.", NoWhy.Idea);
    }

    [Fact]
    public void EachAlgorithmsCandidatesComeInItsOrderAndANodeComesOnceWithTheFirstReason()
    {
        brain.WriteNode("personal", "tea", "kind: information\nsubjects: [test]\n", "Tea");
        brain.WriteNode("personal", "mug", "kind: information\nsubjects: [test]\n", "Mug");
        var nodes = NodeStore.All(ScopeResolver.BrainScope(brain.Home, ScopeNames.Personal)).ToList();

        var candidates = Algorithms.Run(nodes, [new Named("first", "mug"), new NoWhy()]);

        Assert.Equal(["mug", "tea"], candidates.Select(candidate => candidate.Node.Slug));
        Assert.Equal(["first", "no why"], candidates.Select(candidate => candidate.Algorithm));
        Assert.Contains(Algorithms.All, algorithm => algorithm is NoWhy);
    }

    [Fact]
    public void BeforeItsFirstRunAScopeHasNoQueueAndANodeGivenAWhyFallsOutWithoutARun()
    {
        brain.WriteNode("personal", "tea", "kind: information\nsubjects: [test]\n", "Tea");
        brain.WriteNode("personal", "mug", "kind: information\nsubjects: [test]\n", "Mug");
        var queue = Queue("personal");

        var before = queue.Now();
        queue.Run(DateTimeOffset.UnixEpoch);
        File.WriteAllText(Path.Combine(brain.Home, "graph", "personal", "tea.md"), "---\nkind: information\nsubjects: [test]\n---\n# Tea\n\n## Why\nThe user drinks it daily.\n");
        brain.WriteNode("personal", "spoon", "kind: information\nsubjects: [test]\n", "Spoon");
        var after = queue.Now();

        Assert.Null(before.Ran);
        Assert.Empty(before.Candidates);
        Assert.Equal(DateTimeOffset.UnixEpoch, after.Ran);
        Assert.Equal(["mug"], after.Candidates.Select(candidate => candidate.Node.Slug));
    }

    [Fact]
    public void AKeepForNowLastsUntilTheNextRunAndIsCommittedInTheDataRepo()
    {
        brain.WriteNode("global", "tea", "kind: information\nsubjects: [test]\n", "Tea");
        brain.WriteNode("global", "mug", "kind: information\nsubjects: [test]\n", "Mug");
        TempBrain.CommitAll(brain.Home);
        var queue = Queue("global");
        queue.Run(DateTimeOffset.UnixEpoch);

        var kept = queue.Keep("tea", PruneKeep.ForNow);
        var log = TempBrain.Git(brain.Home, "log", "-1", "--format=%s");
        var file = File.ReadAllText(Path.Combine(brain.Home, "prune", "global", "keeps.tsv"));
        var again = queue.Run(DateTimeOffset.UnixEpoch.AddDays(1));
        var after = File.ReadAllText(Path.Combine(brain.Home, "prune", "global", "keeps.tsv"));
        var ran = TempBrain.Git(brain.Home, "log", "-1", "--format=%s");

        Assert.Null(kept.NotCommitted);
        Assert.Equal(["mug"], kept.Candidates.Select(candidate => candidate.Node.Slug));
        Assert.Equal(1, kept.KeptForNow);
        Assert.Equal("prune: keep global:tea for now\n", log);
        Assert.Equal("slug\tmode\tkept\tuntil\ntea\tfor-now\t2026-10-03\t-\n", file);
        Assert.Equal(["mug", "tea"], again.Candidates.Select(candidate => candidate.Node.Slug));
        Assert.Equal(0, again.KeptForNow);
        Assert.Equal("slug\tmode\tkept\tuntil\n", after);
        Assert.Equal("prune global ran again: its keeps for now end\n", ran);
    }

    [Theory]
    [InlineData("global", 6)]
    [InlineData("personal", 12)]
    public void ADontNagLastsTheMonthsOfItsScopeAndThenTheNodeComesBack(string scope, int months)
    {
        brain.WriteNode(scope, "tea", "kind: information\nsubjects: [test]\n", "Tea");
        var queue = Queue(scope);
        queue.Run(DateTimeOffset.UnixEpoch);

        var kept = queue.Keep("tea", PruneKeep.DontNag);
        var lasting = queue.Run(DateTimeOffset.UnixEpoch.AddDays(1));
        brain.Date = TempBrain.Today.AddMonths(months);
        var back = Queue(scope).Now();

        Assert.Equal(months, kept.NagMonths);
        Assert.Empty(kept.Candidates);
        Assert.Equal(1, kept.NotNagged);
        Assert.NotNull(kept.NotCommitted);
        Assert.Empty(lasting.Candidates);
        Assert.Equal(["tea"], back.Candidates.Select(candidate => candidate.Node.Slug));
    }

    [Fact]
    public void AProjectsKeepsAreCommittedInItsDocsBrainAndADontNagLastsThreeMonths()
    {
        brain.MakeProject();
        brain.Init();
        var repo = brain.Cwd;
        File.WriteAllText(Path.Combine(repo, "docs", "brain", "graph", "door.md"), "---\nkind: information\nsubjects: [test]\n---\n# The door opens inward\n");
        TempBrain.CommitAll(repo);
        var name = Path.GetFileName(repo);
        var queue = Queue(name);
        queue.Run(DateTimeOffset.UnixEpoch);

        var kept = queue.Keep("door", PruneKeep.DontNag);
        var file = File.ReadAllText(Path.Combine(repo, "docs", "brain", "prune", "keeps.tsv"));

        Assert.Null(kept.NotCommitted);
        Assert.Equal(3, kept.NagMonths);
        Assert.Equal("slug\tmode\tkept\tuntil\ndoor\tdont-nag\t2026-10-03\t2027-01-03\n", file);
        Assert.Equal($"prune: keep {name}:door, don't nag until 2027-01-03\n", TempBrain.Git(repo, "log", "-1", "--format=%s"));
        Assert.Equal(name + ":door", queue.RefOf("door"));
    }

    [Fact]
    public void AKeepNamesACandidateAndAModeAndPruneNamesAScope()
    {
        brain.WriteNode("global", "tea", "kind: information\nsubjects: [test]\n", "Tea");
        var queue = Queue("global");

        var mode = Assert.Throws<BrainException>(() => queue.Keep("tea", "forever"));
        var none = Assert.Throws<BrainException>(() => queue.Keep("kettle", PruneKeep.ForNow));
        var nowhere = Assert.Throws<BrainException>(() => Queue("nowhere"));

        Assert.Equal("a keep is for-now or dont-nag", mode.Message);
        Assert.Equal("global:kettle is no candidate of prune", none.Message);
        Assert.Equal("nowhere is not personal, global, project or a project in projects.tsv", nowhere.Message);
    }

    private PruneQueue Queue(string scope) => new(brain.Env(TextReader.Null, TextWriter.Null, TextWriter.Null), scope, Algorithms.All);

    /// <summary>An algorithm that picks the one node it names.</summary>
    private sealed class Named(string name, string slug) : IAlgorithm
    {
        public string Name => name;

        public IEnumerable<Pick> Find(IReadOnlyList<Node> nodes) => nodes.Where(node => node.Slug == slug).Select(node => new Pick(node, "named"));
    }
}
