using System.Text.RegularExpressions;

namespace Brain.Workspace;

/// <summary>
/// Lays the railroad out from its facts: which lanes there are, with <see cref="RailBeside"/>, and the order of their
/// rows; <see cref="RailColumns"/> gives them their columns. The default branch is the first track. A landing is a row
/// on it, with the lane it brought under it; a merge commit has the lane it brought in under it the same way. The open
/// end of the default branch leads, then the lane of the workspace's own checkout, then each other worktree, the last
/// worked on first. A branch without a worktree, and a lane that was deleted without landing, stand at their time among
/// the landings, and always above the row they left.
/// </summary>
internal sealed partial class RailPlan
{
    private readonly RailFacts facts;
    private readonly RailStories stories;
    private readonly List<LaneDraft> lanes = [];

    /// <summary>The rows, in blocks no lane is put inside: a landing or a commit with the lanes under it, or an open lane.</summary>
    private readonly List<BlockDraft> blocks = [];

    /// <summary>The lane each commit is drawn on.</summary>
    private readonly Dictionary<string, LaneDraft> lanesOf = new(StringComparer.Ordinal);

    /// <summary>The block that holds the row of a commit.</summary>
    private readonly Dictionary<string, BlockDraft> blocksOf = new(StringComparer.Ordinal);

    /// <summary>The row a track that left a commit starts from: the commit's own, or the landing that ended on it.</summary>
    private readonly Dictionary<string, RowDraft> rowsOf = new(StringComparer.Ordinal);

    /// <summary>The commits of the default branch's own line, where a merged lane stops.</summary>
    private readonly HashSet<string> onLine;

    /// <summary>The commits the lanes beside the line end on, where a lane that grew from another stops.</summary>
    private readonly HashSet<string> tips = new(StringComparer.Ordinal);

    public RailPlan(RailFacts facts)
    {
        this.facts = facts;
        onLine = new HashSet<string>(facts.Line.Select((commit) => commit.Hash), StringComparer.Ordinal);
        stories = new RailStories(facts);
    }

    // navarone: 0000326
    public GitRailroad Draw()
    {
        var main = new LaneDraft(RailLane.Default, facts.Default) { To = facts.Line[0].Hash };
        lanes.Add(main);
        DrawLine(main);
        DrawBeside();
        DrawMainEnd(main);
        return new RailColumns(facts, lanes, blocks).Draw(rowsOf);
    }

    // ---- The default branch's line, with its landings and merges ----

    private void DrawLine(LaneDraft main)
    {
        var landings = new Dictionary<string, RailLanding>(StringComparer.Ordinal);
        foreach (var landing in facts.Landings)
        {
            if (landing.Count > 0)
            {
                landings.TryAdd(landing.To, landing);
            }
        }

        var line = facts.Line;
        var at = 0;
        while (at < line.Count)
        {
            if (!landings.TryGetValue(line[at].Hash, out var landing))
            {
                var alone = new BlockDraft(line[at].At);
                blocks.Add(alone);
                AddCommit(alone, main, line[at]);
                at++;
                continue;
            }

            var landed = new BlockDraft(landing.At);
            blocks.Add(landed);
            var end = Math.Min(line.Count, at + landing.Count);
            AddLanding(landed, landing, at, end);
            at = end;
        }
    }

    /// <summary>A landing's row on the default branch, and under it the commits of the line from <paramref name="first"/> to <paramref name="end"/> on its own lane.</summary>
    private void AddLanding(BlockDraft block, RailLanding landing, int first, int end)
    {
        var lane = new LaneDraft(RailLane.Landed, landing.Name)
        {
            To = landing.To,
            From = facts.Line[end - 1].FirstParent,
            Since = landing.Before,
        };
        lane.Events.AddRange(stories.OfLanding(landing));
        lanes.Add(lane);
        lane.Join = Add(block, new RowDraft(RailRow.Landing, lane, null, landing.At) { OnDefault = true });
        for (var at = first; at < end; at++)
        {
            AddCommit(block, lane, facts.Line[at]);
        }

        blocksOf[landing.To] = block;
        rowsOf[landing.To] = lane.Join;
    }

    /// <summary>A commit's row on <paramref name="lane"/>, and under it the lane of each branch it merged.</summary>
    private void AddCommit(BlockDraft block, LaneDraft lane, RailCommit commit)
    {
        var row = Add(block, new RowDraft(RailRow.Commit, lane, commit, commit.At));
        lanesOf[commit.Hash] = lane;
        blocksOf[commit.Hash] = block;
        rowsOf[commit.Hash] = row;
        foreach (var parent in commit.Parents.Skip(1))
        {
            AddMerged(block, commit, row, parent);
        }
    }

    /// <summary>The lane of a branch a merge commit brought in, under that commit: its head, with its name, and its commits.</summary>
    private void AddMerged(BlockDraft block, RailCommit merge, RowDraft row, string tip)
    {
        var name = facts.Merges.GetValueOrDefault(merge.Hash) ?? MergedName(merge.Subject);
        var lane = new LaneDraft(RailLane.Merged, name) { To = tip, Join = row };
        var commits = Walk(tip, facts.Merged, lane);
        if (commits.Count == 0)
        {
            return;
        }

        lane.Events.AddRange(stories.OfMerge(name, tip, merge.At));
        lanes.Add(lane);
        Add(block, new RowDraft(RailRow.Merged, lane, null, merge.At));
        foreach (var commit in commits)
        {
            AddCommit(block, lane, commit);
        }
    }

    /// <summary>
    /// The commits of a lane from <paramref name="tip"/> back along first parents, as far as <paramref name="held"/> has
    /// them and no other lane does; it notes on the lane the commit it left.
    /// </summary>
    private List<RailCommit> Walk(string tip, IReadOnlyDictionary<string, RailCommit> held, LaneDraft lane)
    {
        var commits = new List<RailCommit>();
        var next = tip;
        while (next is not null && held.TryGetValue(next, out var commit))
        {
            if (lanesOf.ContainsKey(next) || onLine.Contains(next))
            {
                break;
            }

            if (commits.Count > 0 && tips.Contains(next))
            {
                break;
            }

            lanesOf[next] = lane;
            commits.Add(commit);
            next = commit.FirstParent;
        }

        lane.From = next;
        return commits;
    }

    /// <summary>The branch a merge commit's own subject names, as git or a forge writes it; null when it names none.</summary>
    private static string? MergedName(string subject)
    {
        var named = MergeSubject().Match(subject);
        if (!named.Success)
        {
            return null;
        }

        return named.Groups["branch"].Value;
    }

    // ---- What stands beside the line: open branches, worktrees and deleted lanes ----

    private void DrawBeside()
    {
        var merged = lanes.Where((lane) => lane.Kind == RailLane.Merged).Select((lane) => lane.To!).ToHashSet(StringComparer.Ordinal);
        var beside = new RailBeside(facts, stories, merged).All();
        tips.UnionWith(beside.Select((one) => one.Lane.To!));
        foreach (var one in beside)
        {
            one.Commits = Walk(one.Lane.To!, facts.Open, one.Lane);
        }

        foreach (var one in beside.Where((each) => each.Commits.Count == 0))
        {
            one.Lane.From = LeftAt(one.Lane);
        }

        // The last placed comes to stand on top, so the workspace's own goes last.
        foreach (var one in beside.OrderBy((each) => each.Lane.Own).ThenBy((each) => each.At))
        {
            Place(one, beside);
        }
    }

    /// <summary>
    /// The commit a lane without one of its own left: the one it is on, or where it was seen to leave the default branch
    /// when no lane draws that one.
    /// </summary>
    private string? LeftAt(LaneDraft lane)
    {
        if (lanesOf.ContainsKey(lane.To!))
        {
            return lane.To;
        }

        return lane.Base ?? lane.To;
    }

    /// <summary>
    /// Puts a lane's rows among the blocks: a worktree's on top, any other's above the first block that is older than it,
    /// and never under the row it left. The lane it left is placed first. One older than all that was read waits for older
    /// history to be read.
    /// </summary>
    private void Place(BesideDraft one, List<BesideDraft> beside)
    {
        if (one.Placed)
        {
            return;
        }

        one.Placed = true;
        var lane = one.Lane;
        if (lane.From is not null && lanesOf.TryGetValue(lane.From, out var left) && beside.Find((each) => each.Lane == left) is { } parent)
        {
            Place(parent, beside);
        }

        var place = PlaceOf(one);
        if (place is null)
        {
            return;
        }

        lanes.Add(lane);
        var block = new BlockDraft(null);
        if (lane.Worktree is null)
        {
            block = new BlockDraft(one.At);
        }

        Add(block, new RowDraft(HeadKind(lane), lane, null, one.Deleted));
        foreach (var commit in one.Commits)
        {
            AddCommit(block, lane, commit);
        }

        blocks.Insert(place.Value, block);
    }

    private int? PlaceOf(BesideDraft one)
    {
        var place = 0;
        if (one.Lane.Worktree is null)
        {
            place = blocks.FindIndex((block) => block.At is not null && block.At < one.At);
        }

        var left = blocks.Count;
        if (one.Lane.From is { } from && blocksOf.TryGetValue(from, out var block))
        {
            left = blocks.IndexOf(block);
        }

        if (place >= 0)
        {
            return Math.Min(place, left);
        }

        if (left == blocks.Count && facts.More)
        {
            return null;
        }

        return left;
    }

    private static string HeadKind(LaneDraft lane)
    {
        if (lane.Kind == RailLane.Deleted)
        {
            return RailRow.Deleted;
        }

        if (lane.Worktree is null)
        {
            return RailRow.Branch;
        }

        return RailRow.End;
    }

    /// <summary>The head of the default branch, over everything: the open end of its checkout, or its name when none has it checked out.</summary>
    private void DrawMainEnd(LaneDraft main)
    {
        var checkout = facts.Checkouts.FirstOrDefault((one) => one.Branch == facts.Default);
        main.Worktree = checkout?.Path;
        main.Own = facts.IsOwn(main.Worktree);
        var block = new BlockDraft(null);
        Add(block, new RowDraft(HeadKind(main), main, null, null));
        blocks.Insert(0, block);
    }

    private static RowDraft Add(BlockDraft block, RowDraft row)
    {
        block.Rows.Add(row);
        return row;
    }

    [GeneratedRegex(@"^Merge (?:remote-tracking )?(?:branch|pull request #\d+ from) '?(?<branch>[^' ]+)'?", RegexOptions.CultureInvariant)]
    private static partial Regex MergeSubject();
}
