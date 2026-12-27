namespace Brain.Workspace;

/// <summary>
/// A lane as it is laid out: Base is where a deleted one was seen to leave the default branch, From the commit its track
/// leaves, and Since the one its change is counted from, null when that is From.
/// </summary>
internal sealed class LaneDraft(string kind, string? name)
{
    public string Kind { get; } = kind;

    public string? Name { get; } = name;

    public string? Worktree { get; set; }

    public bool Own { get; set; }

    public string? From { get; set; }

    public string? Since { get; init; }

    public string? To { get; init; }

    public string? Base { get; init; }

    public List<RailEvent> Events { get; } = [];

    public RowDraft? Join { get; set; }

    public RowDraft? Fork { get; set; }

    public int? Top { get; set; }

    public int Bottom { get; set; }

    public int Column { get; set; }

    public int Index { get; set; }
}

/// <summary>A row as it is laid out; one on the default branch has its node on that track, whatever its lane.</summary>
internal sealed class RowDraft(string kind, LaneDraft lane, RailCommit? commit, DateTimeOffset? when)
{
    public string Kind { get; } = kind;

    public LaneDraft Lane { get; } = lane;

    public RailCommit? Commit { get; } = commit;

    public DateTimeOffset? When { get; } = when;

    public bool OnDefault { get; init; }

    public int At { get; set; }
}

/// <summary>Rows that stay together, with the time they stand at, null for a worktree's lane, which stands on top.</summary>
internal sealed class BlockDraft(DateTimeOffset? at)
{
    public DateTimeOffset? At { get; } = at;

    public List<RowDraft> Rows { get; } = [];
}

/// <summary>A lane beside the line on its way to its place, with the time it stands at.</summary>
internal sealed class BesideDraft(LaneDraft lane, DateTimeOffset? at)
{
    public LaneDraft Lane { get; } = lane;

    public DateTimeOffset? At { get; } = at;

    public List<RailCommit> Commits { get; set; } = [];

    public bool Placed { get; set; }

    /// <summary>When a lane that is gone was deleted; null for one that stands, or when nothing saw it go.</summary>
    public DateTimeOffset? Deleted { get; init; }
}
