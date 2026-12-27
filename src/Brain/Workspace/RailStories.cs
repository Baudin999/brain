namespace Brain.Workspace;

/// <summary>
/// What happened to each lane of the railroad, from the lives brain saw and the landings git's reflog holds: when it was
/// created, what it was rebased onto, when it landed, and when its branch and its worktree were deleted. A branch that
/// is gone was deleted, also when nothing saw it go: then its deletion has no time.
/// </summary>
internal sealed class RailStories(RailFacts facts)
{
    /// <summary>Whether the branch of <paramref name="life"/> stands still.</summary>
    public bool Stands(BranchLife life) => !life.Deleted && Stands(life.Name);

    /// <summary>Whether the worktree of <paramref name="life"/> stands still.</summary>
    public bool Stands(WorktreeLife life) => !life.Deleted && facts.Checkouts.Any((checkout) => checkout.Path == life.Path);

    /// <summary>A landing: the life its branch had then, with only the rebases since the landing of the same branch before it.</summary>
    public List<RailEvent> OfLanding(RailLanding landing)
    {
        var life = facts.Lives.Branches.LastOrDefault((one) => one.Name == landing.Name && Held(one, landing.At));
        var before = facts.Landings.Where((one) => one.Name == landing.Name && one.At < landing.At).Select((one) => (DateTimeOffset?)one.At).Max();
        var landed = new RailEvent(RailEvent.Landed, landing.At, null);
        if (life is null)
        {
            return [landed, .. Unseen(landing.Name)];
        }

        var rebases = life.Rebases.Where((rebase) => rebase.At <= landing.At && (before is null || rebase.At > before));
        return [Created(life.Created), .. Rebased(rebases), landed, .. Ends(life)];
    }

    /// <summary>
    /// A branch merged at <paramref name="at"/> with a merge commit, <paramref name="tip"/> its last commit; of one brain
    /// never saw nothing more is known than its deletion, and of one the merge does not name not even that.
    /// </summary>
    public List<RailEvent> OfMerge(string? name, string tip, DateTimeOffset at)
    {
        var merged = new RailEvent(RailEvent.Merged, at, null);
        if (name is null)
        {
            return [merged];
        }

        var life = facts.Lives.Branches.LastOrDefault((one) => one.Name == name && one.Tip == tip);
        if (life is null)
        {
            return [merged, .. Unseen(name)];
        }

        return [Created(life.Created), .. Rebased(life.Rebases), merged, .. Ends(life)];
    }

    /// <summary>A branch that stands: the life it has now.</summary>
    public List<RailEvent> OfBranch(string name)
    {
        var life = facts.Lives.Branches.LastOrDefault((one) => one.Name == name && !one.Deleted);
        if (life is null)
        {
            return [];
        }

        return OfLife(life);
    }

    /// <summary>A whole life of a branch, with its worktrees.</summary>
    public List<RailEvent> OfLife(BranchLife life) => [Created(life.Created), .. Rebased(life.Rebases), .. Ends(life)];

    /// <summary>A worktree on no branch, by its folder.</summary>
    public List<RailEvent> OfWorktree(string path)
    {
        var life = facts.Lives.Worktrees.LastOrDefault((one) => one.Path == path && !one.Deleted);
        return [Created(life?.Created)];
    }

    public static List<RailEvent> OfWorktreeLife(WorktreeLife life) => [Created(life.Created), Removed(life)];

    /// <summary>How a life ended: the worktrees that were on it and are gone, and its own deletion.</summary>
    private List<RailEvent> Ends(BranchLife life)
    {
        var ends = new List<RailEvent>();
        foreach (var worktree in facts.Lives.Worktrees)
        {
            if (worktree.Branch == life.Name && !Stands(worktree) && Overlap(worktree, life))
            {
                ends.Add(Removed(worktree));
            }
        }

        if (!Stands(life))
        {
            ends.Add(new RailEvent(RailEvent.BranchDeleted, life.DeletedAt, null));
        }

        return ends;
    }

    private bool Stands(string branch) => facts.Branches.Any((one) => one.Name == branch);

    /// <summary>What is known of a branch brain has no life of: that it was deleted, when it does not stand.</summary>
    private List<RailEvent> Unseen(string branch)
    {
        if (Stands(branch))
        {
            return [];
        }

        return [new RailEvent(RailEvent.BranchDeleted, null, null)];
    }

    /// <summary>Whether <paramref name="life"/> may have been under way at <paramref name="at"/>; a time nothing saw rules nothing out.</summary>
    private static bool Held(BranchLife life, DateTimeOffset at) =>
        !(life.Created > at) && !(life.DeletedAt < at);

    private static bool Overlap(WorktreeLife worktree, BranchLife life) =>
        !(worktree.DeletedAt < life.Created) && !(worktree.Created > life.DeletedAt);

    private static RailEvent Created(DateTimeOffset? at) => new(RailEvent.Created, at, null);

    private static IEnumerable<RailEvent> Rebased(IEnumerable<Rebase> rebases) =>
        rebases.Select((rebase) => new RailEvent(RailEvent.Rebased, rebase.At, rebase.Onto));

    private static RailEvent Removed(WorktreeLife life) => new(RailEvent.WorktreeDeleted, life.DeletedAt, life.Path);
}
