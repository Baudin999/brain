using Brain.Code;
using Brain.Windows;
using Brain.Workspace;

namespace Brain.Tests;

/// <summary>
/// Whether a piece of work landed, asked of a real repo's git and never of what an agent printed: a branch the
/// validator rebased, fast-forwarded the default branch with, then removed with its worktree, landed with the rebased
/// commits; a branch that never reached the default branch did not land; a landing of the same branch name before the
/// builder started, or after its work ended, is another work's. A landing shows the moment the reflog holds it, also
/// to a folder below the repo's top, and the reflog is read again only when git moved a ref.
/// </summary>
public sealed class LandingsTests : IDisposable
{
    private readonly TempBrain brain = new();
    private readonly string repo;
    private readonly string tree;
    private readonly Records records;

    public LandingsTests()
    {
        repo = Path.Combine(brain.Root, "lens");
        Directory.CreateDirectory(repo);
        TempBrain.CommitAll(repo);
        TempBrain.Git(repo, "branch", "-M", "main");
        tree = Path.Combine(repo, ".claude", "worktrees", "lens");
        records = new Records(new WindowLog(brain.Home, WorkspaceServer.LogDir, "lens", TimeProvider.System), TimeProvider.System);
    }

    public void Dispose() => brain.Dispose();

    [Fact]
    public void ARebasedBranchLandedWithItsRebasedCommitsAfterItsWorktreeAndBranchAreGone()
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-1);
        TempBrain.Git(repo, "worktree", "add", "-q", tree, "-b", "lens", "main");
        Commit(tree, "Draw the lens");
        Commit(tree, "Test the lens");
        var built = Hashes(tree, "main..lens");
        Commit(repo, "Something else on main");
        var before = Short(repo, "main");
        TempBrain.Git(tree, "rebase", "-q", "main");
        TempBrain.Git(repo, "merge", "-q", "--ff-only", "lens");
        TempBrain.Git(repo, "worktree", "remove", tree);
        TempBrain.Git(repo, "branch", "-q", "-d", "lens");

        var landing = new Landings(repo, records).Of("lens", since, until: null);

        var landed = Hashes(repo, before + "..main");
        Assert.NotNull(landing);
        Assert.Equal($"{before}..{Short(repo, "main")}", landing.Range);
        Assert.Equal(landed, landing.Commits.Select((commit) => commit.Hash));
        Assert.Equal(["Draw the lens", "Test the lens"], landing.Commits.Select((commit) => commit.Subject));
        Assert.Empty(landed.Intersect(built));
        Assert.InRange(landing.At, since, DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public void ABranchThatNeverReachedTheDefaultBranchDidNotLand()
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-1);
        TempBrain.Git(repo, "worktree", "add", "-q", tree, "-b", "lens", "main");
        Commit(tree, "Draw the lens");

        Assert.Null(new Landings(repo, records).Of("lens", since, until: null));
    }

    [Fact]
    public void ALandingOfTheSameBranchBeforeTheBuilderStartedIsAnotherWorks()
    {
        TempBrain.Git(repo, "worktree", "add", "-q", tree, "-b", "lens", "main");
        Commit(tree, "Draw the lens");
        TempBrain.Git(repo, "merge", "-q", "--ff-only", "lens");

        Assert.Null(new Landings(repo, records).Of("lens", DateTimeOffset.UtcNow.AddMinutes(1), until: null));
    }

    [Fact]
    public void ALandingOfTheSameBranchAfterTheWorkEndedIsALaterWorks()
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-2);
        var ended = DateTimeOffset.UtcNow.AddMinutes(-1);
        TempBrain.Git(repo, "worktree", "add", "-q", tree, "-b", "lens", "main");
        Commit(tree, "Draw the lens");
        TempBrain.Git(repo, "merge", "-q", "--ff-only", "lens");

        Assert.Null(new Landings(repo, records).Of("lens", since, ended));
    }

    /// <summary>
    /// A work still under way lands the moment git's reflog holds its fast-forward, with no report after it; while no ref
    /// moved, a read asks git nothing.
    /// </summary>
    [Fact]
    public void ALandingShowsTheMomentTheReflogHoldsItAndAReadAsksGitAgainOnlyOnceARefMoved()
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-2);
        TempBrain.Git(repo, "worktree", "add", "-q", tree, "-b", "lens", "main");
        Commit(tree, "Draw the lens");
        var early = new Landings(repo, records).Of("lens", since, until: null);
        var reads = ReflogReads();
        var again = new Landings(repo, records).Of("lens", since, until: null);
        var unmoved = ReflogReads();
        TempBrain.Git(repo, "merge", "-q", "--ff-only", "lens");

        var landing = new Landings(repo, records).Of("lens", since, until: null);

        Assert.Null(early);
        Assert.Null(again);
        Assert.Equal(reads, unmoved);
        Assert.NotNull(landing);
        Assert.Equal(reads + 1, ReflogReads());
    }

    /// <summary>A session that runs in a folder below the repo's top sees the repo's landings all the same.</summary>
    [Fact]
    public void AFolderBelowTheRepositorysTopSeesItsLanding()
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-1);
        var below = Path.Combine(repo, "src");
        Directory.CreateDirectory(below);
        TempBrain.Git(repo, "worktree", "add", "-q", tree, "-b", "lens", "main");
        Commit(tree, "Draw the lens");
        TempBrain.Git(repo, "merge", "-q", "--ff-only", "lens");

        Assert.NotNull(new Landings(below, records).Of("lens", since, until: null));
    }

    /// <summary>How many times the server read a reflog, by its records.</summary>
    private int ReflogReads() => records.Since(0).Records.Count((record) => record.Name == "git" && record.Args.StartsWith("reflog", StringComparison.Ordinal));

    /// <summary>Commits a new file in <paramref name="directory"/>, named for <paramref name="subject"/>.</summary>
    private static void Commit(string directory, string subject)
    {
        var file = subject.Replace(' ', '-') + ".txt";
        File.WriteAllText(Path.Combine(directory, file), subject);
        TempBrain.Git(directory, "add", file);
        TempBrain.Git(directory, "commit", "-q", "-m", subject);
    }

    private static string Short(string directory, string commit) => TempBrain.Git(directory, "rev-parse", "--short", commit).Trim();

    private static List<string> Hashes(string directory, string range) =>
        [.. TempBrain.Git(directory, "log", "--reverse", "--format=%h", range).Split('\n', StringSplitOptions.RemoveEmptyEntries)];
}
