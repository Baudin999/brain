using System.Globalization;
using Brain.Windows;

namespace Brain.Workspace;

/// <summary>One entry of a branch's reflog: the commit it moved to, when, in unix seconds, and what git said of it.</summary>
internal sealed record ReflogEntry(string Hash, long At, string Said);

/// <summary>One move of a branch: the commit it left, the commit it moved to, when, in unix seconds, and what git said of it.</summary>
internal sealed record BranchMove(string Before, string After, long At, string Said);

/// <summary>
/// The reflog of a branch, which keeps how the branch moved, and the default branch of a repo, whose reflog holds its
/// landings: the branch the primary checkout is on, else the one <c>origin/HEAD</c> names.
/// </summary>
internal static class Reflog
{
    /// <summary>git's format for a commit's short hash.</summary>
    public const string Short = "%h";

    /// <summary>git's format for a commit's full hash.</summary>
    public const string Full = "%H";

    private const string OriginHead = "refs/remotes/origin/HEAD";
    private const string Origin = "origin/";

    /// <summary>The default branch among <paramref name="checkouts"/> of the repo at <paramref name="repo"/>; null when it has none.</summary>
    public static string? DefaultBranch(string repo, IReadOnlyList<Checkout> checkouts, Records records)
    {
        if (checkouts.Count > 0 && checkouts[0].Branch is { } primary)
        {
            return primary;
        }

        var run = records.Time("git", "symbolic-ref origin/HEAD", null, () => Git.Run(repo, "symbolic-ref", "-q", "--short", OriginHead));
        var named = run.Output.Trim();
        if (!run.Ok || !named.StartsWith(Origin, StringComparison.Ordinal))
        {
            return null;
        }

        return named[Origin.Length..];
    }

    /// <summary>Every entry of <paramref name="branch"/>'s reflog, the newest first, its hashes in <paramref name="hash"/>'s format; none when git cannot tell.</summary>
    public static IReadOnlyList<ReflogEntry> Entries(string repo, string branch, string hash, Records records)
    {
        var run = records.Time("git", "reflog " + branch, null, () => Git.Run(repo, "log", "-g", "--date=unix", $"--format={hash}%x09%gd%x09%gs", "refs/heads/" + branch, "--"));
        if (!run.Ok)
        {
            return [];
        }

        var entries = new List<ReflogEntry>();
        foreach (var line in run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\t', 3);
            if (parts.Length != 3 || When(parts[1]) is not { } at)
            {
                continue;
            }

            entries.Add(new ReflogEntry(parts[0], at, parts[2]));
        }

        return entries;
    }

    /// <summary>The moves <paramref name="entries"/> tell of, the newest first: each entry with the one before it.</summary>
    public static IReadOnlyList<BranchMove> Moves(IReadOnlyList<ReflogEntry> entries)
    {
        var moves = new List<BranchMove>();
        for (var at = 0; at + 1 < entries.Count; at++)
        {
            moves.Add(new BranchMove(entries[at + 1].Hash, entries[at].Hash, entries[at].At, entries[at].Said));
        }

        return moves;
    }

    /// <summary>The time of a reflog selector as git prints it with unix dates, <c>main@{1794556489}</c>; null for any other.</summary>
    private static long? When(string selector)
    {
        var open = selector.LastIndexOf('{');
        if (open < 0 || !selector.EndsWith('}'))
        {
            return null;
        }

        if (!long.TryParse(selector[(open + 1)..^1], CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }

        return seconds;
    }
}
