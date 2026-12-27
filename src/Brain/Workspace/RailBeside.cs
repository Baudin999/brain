namespace Brain.Workspace;

/// <summary>
/// What stands beside the default branch's line on the railroad, told from the facts: each branch and worktree that has
/// not landed, and each that brain saw and is gone without landing. Each is a lane with the commit it ends on and its
/// story, not yet its commits or its place.
/// </summary>
/// <param name="merged">The commits that ended a lane a merge commit brought in.</param>
internal sealed class RailBeside(RailFacts facts, RailStories stories, IReadOnlySet<string> merged)
{
    /// <summary>The worktrees that stand, but for the one the default branch is checked out in.</summary>
    private readonly List<Checkout> checkouts =
        [.. facts.Checkouts
            .Where((checkout) => checkout.Branch != facts.Default)
            .Where((checkout) => checkout.Head.Length > 0)
            .Where((checkout) => Directory.Exists(checkout.Path))];

    // navarone: 0000335
    public List<BesideDraft> All() => [.. OpenBranches(), .. DetachedWorktrees(), .. GoneBranches(), .. GoneWorktrees()];

    /// <summary>Each branch that has not landed, or has a worktree still, but for the default branch.</summary>
    private List<BesideDraft> OpenBranches()
    {
        var open = new List<BesideDraft>();
        foreach (var branch in facts.Branches.Where((one) => one.Name != facts.Default))
        {
            var worktree = checkouts.Find((one) => one.Branch == branch.Name)?.Path;
            if (worktree is null && HasLanded(branch.Name, branch.Tip))
            {
                continue;
            }

            var lane = new LaneDraft(RailLane.Open, branch.Name) { To = branch.Tip, Worktree = worktree, Own = facts.IsOwn(worktree) };
            lane.Events.AddRange(stories.OfBranch(branch.Name));
            open.Add(new BesideDraft(lane, branch.At));
        }

        return open;
    }

    /// <summary>Each worktree that is on no branch.</summary>
    private List<BesideDraft> DetachedWorktrees()
    {
        var detached = new List<BesideDraft>();
        foreach (var checkout in checkouts.Where((one) => one.Branch is null))
        {
            var lane = new LaneDraft(RailLane.Open, null) { To = checkout.Head, Worktree = checkout.Path, Own = facts.IsOwn(checkout.Path) };
            lane.Events.AddRange(stories.OfWorktree(checkout.Path));
            detached.Add(new BesideDraft(lane, TimeOf(checkout.Head)));
        }

        return detached;
    }

    /// <summary>Each branch brain saw that is gone and never landed.</summary>
    private List<BesideDraft> GoneBranches()
    {
        var gone = new List<BesideDraft>();
        foreach (var life in facts.Lives.Branches.Where((one) => one.Name != facts.Default))
        {
            if (stories.Stands(life) || HasLanded(life.Name, life.Tip))
            {
                continue;
            }

            var lane = new LaneDraft(RailLane.Deleted, life.Name) { To = life.Tip, Base = life.Base };
            lane.Events.AddRange(stories.OfLife(life));
            gone.Add(new BesideDraft(lane, life.DeletedAt ?? TimeOf(life.Tip)) { Deleted = life.DeletedAt });
        }

        return gone;
    }

    /// <summary>Each worktree brain saw on no branch that is gone.</summary>
    private List<BesideDraft> GoneWorktrees()
    {
        var gone = new List<BesideDraft>();
        foreach (var life in facts.Lives.Worktrees.Where((one) => one.Branch is null))
        {
            if (stories.Stands(life))
            {
                continue;
            }

            var lane = new LaneDraft(RailLane.Deleted, null) { To = life.Head, Base = life.Base };
            lane.Events.AddRange(RailStories.OfWorktreeLife(life));
            gone.Add(new BesideDraft(lane, life.DeletedAt ?? TimeOf(life.Head)) { Deleted = life.DeletedAt });
        }

        return gone;
    }

    /// <summary>When the commit of an open or a deleted lane was made; null when it was not read.</summary>
    private DateTimeOffset? TimeOf(string hash) => facts.Open.GetValueOrDefault(hash)?.At;

    /// <summary>Whether the branch <paramref name="name"/> landed or was merged with <paramref name="tip"/> as its last commit, and the default branch holds it still.</summary>
    private bool HasLanded(string name, string tip)
    {
        if (facts.Open.ContainsKey(tip))
        {
            return false;
        }

        return merged.Contains(tip) || facts.Landings.Any((landing) => landing.Name == name && landing.To == tip);
    }
}
