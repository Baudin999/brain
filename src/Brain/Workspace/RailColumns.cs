namespace Brain.Workspace;

/// <summary>
/// Numbers the rows of a railroad laid out in blocks and gives each lane its column: the default branch the first, and
/// each other lane the first one free from its first row to the row it left.
/// </summary>
internal sealed class RailColumns(RailFacts facts, IReadOnlyList<LaneDraft> lanes, IReadOnlyList<BlockDraft> blocks)
{
    /// <summary>
    /// The railroad as the window draws it; <paramref name="rowsOf"/> has the row a track that left a commit starts from.
    /// </summary>
    // navarone: 0000336
    public GitRailroad Draw(IReadOnlyDictionary<string, RowDraft> rowsOf)
    {
        for (var at = 0; at < lanes.Count; at++)
        {
            lanes[at].Index = at;
        }

        var rows = blocks.SelectMany((block) => block.Rows).ToList();
        for (var at = 0; at < rows.Count; at++)
        {
            var row = rows[at];
            row.At = at;
            if (row.OnDefault)
            {
                continue;
            }

            row.Lane.Top ??= at;
            row.Lane.Bottom = at;
        }

        foreach (var lane in lanes.Skip(1))
        {
            if (lane.From is not null)
            {
                lane.Fork = rowsOf.GetValueOrDefault(lane.From);
            }
        }

        var columns = Columns(rows.Count);
        return new GitRailroad(facts.Default, [.. lanes.Select(Drawn)], [.. rows.Select(Drawn)], columns, facts.More);
    }

    /// <summary>Gives each lane its column, the landings and merges first and then the shortest, and says how many there are.</summary>
    private int Columns(int rows)
    {
        // For each column, the rows its lanes take: from the first to the one before the last.
        var taken = new List<List<(int First, int End)>> { new() { (0, rows) } };
        var order = lanes.Skip(1).OrderBy((lane) => lane.Join is null).ThenBy((lane) => EndOf(lane, rows) - lane.Top!.Value);
        foreach (var lane in order)
        {
            var first = lane.Top!.Value;
            if (lane.Join is not null)
            {
                first = lane.Join.At + 1;
            }

            var end = Math.Max(EndOf(lane, rows), first + 1);
            var column = taken.FindIndex((spans) => spans.TrueForAll((span) => end <= span.First || first >= span.End));
            if (column < 0)
            {
                column = taken.Count;
                taken.Add([]);
            }

            taken[column].Add((first, end));
            lane.Column = column;
        }

        return taken.Count;
    }

    private static int EndOf(LaneDraft lane, int rows) => lane.Fork?.At ?? rows;

    private RailLane Drawn(LaneDraft lane) => new(
        lane.Kind,
        lane.Name,
        lane.Worktree,
        lane.Own,
        lane.Since ?? lane.From,
        lane.To,
        lane.Column,
        lane.Top ?? 0,
        lane.Bottom,
        lane.Join?.At,
        ColumnOf(lane.Join),
        lane.Fork?.At,
        ColumnOf(lane.Fork),
        lane.Events);

    private RailRow Drawn(RowDraft row) => new(row.Kind, row.Lane.Index, ColumnOf(row), row.Commit?.Hash, row.Commit?.Subject, row.When);

    private static int ColumnOf(RowDraft? row)
    {
        if (row is null || row.OnDefault)
        {
            return 0;
        }

        return row.Lane.Column;
    }
}
