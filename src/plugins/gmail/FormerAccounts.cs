namespace Brain.Gmail;

/// <summary>
/// What stands in the directory that held the accounts before the store's own: the accounts a move brings over, those
/// it leaves because the store holds another file of the same name, and the paths of the files that are no account's.
/// All three are empty when the directory is gone.
/// </summary>
internal sealed record FormerAccounts(
    string Directory,
    IReadOnlyList<string> Moving,
    IReadOnlyList<string> Clashing,
    IReadOnlyList<string> Others)
{
    /// <summary>What a move into <paramref name="store"/> did with each of them, one line each.</summary>
    public IReadOnlyList<string> Said(string store)
    {
        var lines = new List<string>();
        foreach (var name in Moving)
        {
            lines.Add($"moved      gmail {name}: its client and login, from {Directory} to {store}");
        }

        if (Moving.Count > 0)
        {
            lines.Add("restart    every Claude Code session open now: its Gmail server still looks in the old directory");
        }

        foreach (var name in Clashing)
        {
            lines.Add($"kept       gmail {name} in {Directory}: {store} holds another {name}, which is the one in use. Delete the old file when you no longer need it");
        }

        foreach (var path in Others)
        {
            lines.Add($"kept       {path}: it is no account's file, so it was not moved. Delete it when you no longer need it");
        }

        return lines;
    }
}
