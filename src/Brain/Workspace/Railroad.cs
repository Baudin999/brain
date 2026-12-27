using System.Globalization;

namespace Brain.Workspace;

/// <summary>A commit as the railroad reads it.</summary>
internal sealed record RailCommit(string Hash, IReadOnlyList<string> Parents, DateTimeOffset At, string Subject)
{
    /// <summary>The commit it was made on; null for the first of a history.</summary>
    public string? FirstParent
    {
        get
        {
            if (Parents.Count == 0)
            {
                return null;
            }

            return Parents[0];
        }
    }
}

/// <summary>A branch that stands: its name, the commit it is on, and when that commit was made.</summary>
internal sealed record RailBranch(string Name, string Tip, DateTimeOffset At);

/// <summary>
/// A landing on the default branch, from its reflog: the branch it named, the commit it ended on, and when. Count is how
/// many commits of the default branch's own line it brought, the newest being the one it ended on, and Before is where the
/// default branch was until then.
/// </summary>
internal sealed record RailLanding(string Name, string Before, string To, DateTimeOffset At, int Count);

/// <summary>
/// What the railroad is drawn from, all read from git and from brain's record of the repo: the default branch's own
/// line of commits, the newest first, the landings on it and the names of the branches merged into it, by the merge
/// commit; the commits its merges brought in, by hash; those only open and deleted lanes hold; the branches and
/// checkouts that stand, and the lives brain saw.
/// </summary>
internal sealed record RailFacts(
    string Default,
    IReadOnlyList<RailCommit> Line,
    bool More,
    IReadOnlyList<RailLanding> Landings,
    IReadOnlyDictionary<string, string> Merges,
    IReadOnlyDictionary<string, RailCommit> Merged,
    IReadOnlyDictionary<string, RailCommit> Open,
    IReadOnlyList<RailBranch> Branches,
    IReadOnlyList<Checkout> Checkouts,
    string? Own,
    RepoLives Lives)
{
    /// <summary>Whether <paramref name="worktree"/> is the checkout the workspace is in.</summary>
    public bool IsOwn(string? worktree) => worktree is not null && worktree == Own;
}

/// <summary>
/// Reads the railroad of a repo. We land by fast-forward, so a landing is no commit: the default branch's reflog holds
/// its branch's name, its time and its range, also once the branch is gone. What git keeps no trace of, the time a
/// branch or a worktree was deleted, comes from brain's own <see cref="RepoRecord"/>.
/// </summary>
internal sealed class Railroad(string root, GitCalls calls, RepoRecord record, Brain.Windows.Records records)
{
    private const string FastForward = ": Fast-forward";
    private const string Merge = "merge ";
    private const string MergeMade = ": Merge made by ";
    private const string Format = "--format=%H%x00%P%x00%ct%x00%s";
    private const double Budget = WorkspaceGit.StatusBudget;

    /// <summary>The most commits read of open and deleted lanes together.</summary>
    private const int MaxOpen = 500;

    /// <summary>The most commits of the default branch a window may ask for at once.</summary>
    private const int MaxLine = 50_000;

    /// <summary>The railroad over the newest <paramref name="count"/> commits of the default branch's own line.</summary>
    // navarone: 0000327
    public GitRailroad Read(int count)
    {
        if (WorktreeList.Read(root, records) is not { } checkouts)
        {
            throw new BrainException("git could not list the worktrees");
        }

        var name = Reflog.DefaultBranch(root, checkouts, records);
        var branches = Branches(out var upstreams);
        if (name is null || branches.All((branch) => branch.Name != name))
        {
            return new GitRailroad(null, [], [], 0, false);
        }

        var asked = Math.Clamp(count, 1, MaxLine);
        var line = Commits("log " + name, "log", "--first-parent", "-n", Text(asked + 1), Format, "refs/heads/" + name, "--");
        var more = line.Count > asked;
        if (more)
        {
            line.RemoveAt(asked);
        }

        var moves = Reflog.Moves(Reflog.Entries(root, name, Reflog.Full, records));
        var lives = record.Read();
        var facts = new RailFacts(
            name,
            line,
            more,
            Landings(moves, line, upstreams.GetValueOrDefault(name)),
            Merges(moves),
            Merged(line),
            Open(name, branches, checkouts, lives),
            branches,
            checkouts,
            OwnCheckout(),
            lives);
        return new RailPlan(facts).Draw();
    }

    /// <summary>The top of the checkout the workspace is in.</summary>
    private string? OwnCheckout()
    {
        var run = calls.Try("rev-parse --show-toplevel", "rev-parse", "--show-toplevel");
        if (!run.Ok)
        {
            return null;
        }

        return run.Output.TrimEnd('\n');
    }

    private List<RailBranch> Branches(out Dictionary<string, string> upstreams)
    {
        var run = calls.Run("for-each-ref refs/heads", Budget, "could not list the branches", "for-each-ref", "--format=%(refname:lstrip=2)%00%(objectname)%00%(committerdate:unix)%00%(upstream:lstrip=2)", "refs/heads");
        var branches = new List<RailBranch>();
        upstreams = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            branches.Add(new RailBranch(parts[0], parts[1], Time(parts[2])));
            upstreams[parts[0]] = parts[3];
        }

        return branches;
    }

    /// <summary>
    /// The landings among the default branch's <paramref name="moves"/>: each fast-forward with a branch, but not one
    /// with its own <paramref name="upstream"/>, which only catches up. One the branch no longer holds, as after a
    /// reset, is none; one that ended on a commit older than <paramref name="line"/> is kept with no count.
    /// </summary>
    private List<RailLanding> Landings(IReadOnlyList<BranchMove> moves, List<RailCommit> line, string? upstream)
    {
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var at = 0; at < line.Count; at++)
        {
            places[line[at].Hash] = at;
        }

        var landings = new List<RailLanding>();
        foreach (var move in moves)
        {
            var branch = Named(move.Said, FastForward);
            if (branch is null || branch == upstream)
            {
                continue;
            }

            var at = DateTimeOffset.FromUnixTimeSeconds(move.At);
            landings.Add(new RailLanding(branch, move.Before, move.After, at, Count(move, places)));
        }

        return landings;
    }

    /// <summary>
    /// How many commits of the default branch's line <paramref name="move"/> brought. Between two commits read, that is
    /// how far apart they are; a move that began before those read is counted by git.
    /// </summary>
    private int Count(BranchMove move, Dictionary<string, int> places)
    {
        if (!places.TryGetValue(move.After, out var newest))
        {
            return 0;
        }

        if (places.TryGetValue(move.Before, out var oldest))
        {
            return Math.Max(0, oldest - newest);
        }

        var run = calls.Try("rev-list " + move.After, "rev-list", "--count", "--first-parent", move.After, "^" + move.Before);
        if (!run.Ok)
        {
            return 0;
        }

        return int.Parse(run.Output.Trim(), CultureInfo.InvariantCulture);
    }

    /// <summary>The branches the default branch merged with a merge commit, by that commit.</summary>
    private static Dictionary<string, string> Merges(IReadOnlyList<BranchMove> moves)
    {
        var merges = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var move in moves)
        {
            if (Named(move.Said, MergeMade) is { } branch)
            {
                merges[move.After] = branch;
            }
        }

        return merges;
    }

    /// <summary>The branch a reflog entry says was merged, <c>merge lens: Fast-forward</c>; null when it says something else.</summary>
    private static string? Named(string said, string ending)
    {
        var end = said.IndexOf(ending, StringComparison.Ordinal);
        if (end < Merge.Length || !said.StartsWith(Merge, StringComparison.Ordinal))
        {
            return null;
        }

        return said[Merge.Length..end];
    }

    /// <summary>The commits the merge commits of <paramref name="line"/> brought in, no older than the line itself.</summary>
    private Dictionary<string, RailCommit> Merged(List<RailCommit> line)
    {
        var tips = line.SelectMany((commit) => commit.Parents.Skip(1)).Distinct().ToList();
        if (tips.Count == 0)
        {
            return [];
        }

        return ByHash(Commits("log merged", ["log", "-n", Text(line.Count * 5), Format, .. tips, "^" + line[^1].Hash, "--"]));
    }

    /// <summary>
    /// The commits of every branch, checkout and life brain saw that the default branch <paramref name="name"/> does not
    /// hold. One git has cleaned away since is left out.
    /// </summary>
    private Dictionary<string, RailCommit> Open(string name, List<RailBranch> branches, IReadOnlyList<Checkout> checkouts, RepoLives lives)
    {
        var tips = branches.Select((branch) => branch.Tip)
            .Concat(checkouts.Select((checkout) => checkout.Head))
            .Concat(lives.Branches.Select((life) => life.Tip))
            .Concat(lives.Worktrees.Select((life) => life.Head))
            .Where((tip) => tip.Length > 0)
            .Distinct();
        return ByHash(Commits("log open", ["log", "--ignore-missing", "-n", Text(MaxOpen), Format, .. tips, "^refs/heads/" + name, "--"]));
    }

    private static Dictionary<string, RailCommit> ByHash(List<RailCommit> commits)
    {
        var held = new Dictionary<string, RailCommit>(StringComparer.Ordinal);
        foreach (var commit in commits)
        {
            held[commit.Hash] = commit;
        }

        return held;
    }

    private List<RailCommit> Commits(string args, params string[] arguments)
    {
        var run = calls.Run(args, Budget, "could not read the history", arguments);
        var commits = new List<RailCommit>();
        foreach (var line in run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0', 4);
            var parents = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            commits.Add(new RailCommit(parts[0], parents, Time(parts[2]), parts[3]));
        }

        return commits;
    }

    private static DateTimeOffset Time(string seconds) =>
        DateTimeOffset.FromUnixTimeSeconds(long.Parse(seconds, CultureInfo.InvariantCulture));

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
