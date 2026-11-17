using System.Collections.Concurrent;
using Brain.Windows;

namespace Brain.Code;

/// <summary>
/// Whether a piece of work landed, asked of git in the repo at <paramref name="repo"/>: the default branch, the branch
/// the primary checkout is on, landed the work when its reflog holds a fast-forward of the work's branch, as the
/// validator's <c>git merge --ff-only &lt;branch&gt;</c> writes it, after the builder started and, once every agent of the
/// work ended, by the time the last of them wrote. The reflog keeps it once the worktree is removed and the branch
/// deleted, and its range holds the commits as they landed, rebased or not. A landing shows the moment the reflog holds
/// it, before the validator reports. Each git call is a record. The reflog is read again only when a file git writes
/// with every move of a ref changed: the primary checkout's <c>HEAD</c>, the default branch's reflog file, or the
/// reftable's table list. Seeing that costs a stat, so a read per streamed line or per poll costs no git while nothing
/// moved. The commits of a range, which never change, are read once for the life of the process.
/// </summary>
internal sealed class Landings(string repo, Records records)
{
    private const string FastForward = ": Fast-forward";
    private const string Merge = "merge ";
    private const string BranchLine = "branch refs/heads/";

    private static readonly ConcurrentDictionary<(string Repo, string Range), IReadOnlyList<CodeCommit>> Known = new();

    /// <summary>The common git dir of each repo, asked of git once; null for a folder git says is in no repo.</summary>
    private static readonly ConcurrentDictionary<string, string?> CommonDirs = new();

    private static readonly ConcurrentDictionary<string, Reflog> Reflogs = new();

    /// <summary>
    /// The landing of a work on <paramref name="branch"/> whose builder started at <paramref name="since"/>: the first
    /// fast-forward of the default branch with it from then until <paramref name="until"/>, with no end while
    /// <paramref name="until"/> is null; null when there is none.
    /// </summary>
    // navarone: 0000230
    public Landing? Of(string? branch, DateTimeOffset? since, DateTimeOffset? until)
    {
        if (branch is null)
        {
            return null;
        }

        var move = FirstFastForward(branch, since, until);
        if (move is null)
        {
            return null;
        }

        var at = DateTimeOffset.FromUnixTimeSeconds(move.At);
        return new Landing(move.Range, at, Commits(move.Range));
    }

    /// <summary>The first fast-forward of the default branch with <paramref name="branch"/> from <paramref name="since"/> to <paramref name="until"/>; with no time, either end is open.</summary>
    private Move? FirstFastForward(string branch, DateTimeOffset? since, DateTimeOffset? until)
    {
        var said = Merge + branch + FastForward;
        var from = since?.ToUnixTimeSeconds() ?? long.MinValue;
        var to = until?.ToUnixTimeSeconds() ?? long.MaxValue;
        Move? first = null;
        foreach (var move in Moves())
        {
            if (move.Said != said)
            {
                continue;
            }

            if (move.At < from || move.At > to)
            {
                continue;
            }

            // The reflog is newest first, so the last one met is the first.
            first = move;
        }

        return first;
    }

    /// <summary>
    /// Every move of the default branch, the newest first, with none when git cannot tell: the reflog last read while
    /// the files git writes with each move are as they were then, and else read anew.
    /// </summary>
    private IReadOnlyList<Move> Moves()
    {
        if (CommonDir() is not { } common)
        {
            return [];
        }

        Reflogs.TryGetValue(repo, out var known);
        var stamp = Stamp(common, known?.Branch);
        if (known is not null && known.Stamp == stamp)
        {
            return known.Moves;
        }

        // Stamped before the read: a move between the two is read now and read again next time, never lost.
        var branch = DefaultBranch();
        var read = Stamp(common, branch);
        var moves = ReadMoves(branch);
        Reflogs[repo] = new Reflog(read, branch, moves);
        return moves;
    }

    /// <summary>The repo's common git dir, asked of git once; null for a folder with no <c>.git</c> or one git says is in no repo.</summary>
    private string? CommonDir()
    {
        var dotGit = Path.Combine(repo, ".git");
        if (!Directory.Exists(dotGit) && !File.Exists(dotGit))
        {
            return null;
        }

        return CommonDirs.GetOrAdd(repo, AskCommonDir);
    }

    private string? AskCommonDir(string folder)
    {
        var run = records.Time("git", "common dir", null, () => Git.Run(folder, "rev-parse", "--path-format=absolute", "--git-common-dir"));
        if (!run.Ok)
        {
            return null;
        }

        return run.Output.Trim();
    }

    /// <summary>
    /// What the files git writes with each move of the default branch say of their size and time: the primary
    /// checkout's <c>HEAD</c>, which names the branch, the reflog of <paramref name="branch"/>, and the reftable's list.
    /// </summary>
    private static string Stamp(string common, string? branch)
    {
        var head = FileStamp(Path.Combine(common, "HEAD"));
        var tables = FileStamp(Path.Combine(common, "reftable", "tables.list"));
        var log = string.Empty;
        if (branch is not null)
        {
            log = FileStamp(Path.Combine(common, "logs", "refs", "heads", branch));
        }

        return $"{head}|{log}|{tables}";
    }

    private static string FileStamp(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return "none";
        }

        return $"{file.Length}@{file.LastWriteTimeUtc.Ticks}";
    }

    private List<Move> ReadMoves(string? branch)
    {
        if (branch is null)
        {
            return [];
        }

        var run = records.Time("git", "reflog " + branch, null, () => Git.Run(repo, "log", "-g", "--date=unix", "--format=%h%x09%gd%x09%gs", "refs/heads/" + branch));
        if (!run.Ok)
        {
            return [];
        }

        var lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var read = new List<Move>();
        for (var at = 0; at + 1 < lines.Length; at++)
        {
            var entry = lines[at].Split('\t', 3);
            if (entry.Length != 3)
            {
                continue;
            }

            var when = When(entry[1]);
            if (when is null)
            {
                continue;
            }

            var before = lines[at + 1].Split('\t', 2)[0];
            read.Add(new Move(before + ".." + entry[0], when.Value, entry[2]));
        }

        return read;
    }

    /// <summary>The branch the primary checkout of the repo is on, the default branch; null when it is on none.</summary>
    private string? DefaultBranch()
    {
        var run = records.Time("git", "worktree list", null, () => Git.Run(repo, "worktree", "list", "--porcelain"));
        if (!run.Ok)
        {
            return null;
        }

        foreach (var line in run.Output.Split('\n'))
        {
            if (line.Length == 0)
            {
                return null;
            }

            if (line.StartsWith(BranchLine, StringComparison.Ordinal))
            {
                return line[BranchLine.Length..];
            }
        }

        return null;
    }

    /// <summary>The time of a reflog selector as git prints it with unix dates, <c>main@{1794556489}</c>; null for any other.</summary>
    private static long? When(string selector)
    {
        var open = selector.LastIndexOf('{');
        if (open < 0 || !selector.EndsWith('}'))
        {
            return null;
        }

        if (!long.TryParse(selector[(open + 1)..^1], System.Globalization.CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }

        return seconds;
    }

    /// <summary>The commits of <paramref name="range"/>, the oldest first; none when git cannot list them.</summary>
    private IReadOnlyList<CodeCommit> Commits(string range)
    {
        if (Known.TryGetValue((repo, range), out var known))
        {
            return known;
        }

        var run = records.Time("git", "log " + range, null, () => Git.Run(repo, "log", "--reverse", "--format=%h%x09%s", range));
        if (!run.Ok)
        {
            return [];
        }

        var commits = new List<CodeCommit>();
        foreach (var line in run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\t', 2);
            if (parts.Length == 2)
            {
                commits.Add(new CodeCommit(parts[0], parts[1]));
            }
        }

        Known[(repo, range)] = commits;
        return commits;
    }

    /// <summary>The moves of the default branch <paramref name="Branch"/>, read while git's files said <paramref name="Stamp"/>.</summary>
    private sealed record Reflog(string Stamp, string? Branch, IReadOnlyList<Move> Moves);

    /// <summary>A work's landing: the range it moved the default branch by, <c>a..b</c>, when, and its commits, the oldest first.</summary>
    internal sealed record Landing(string Range, DateTimeOffset At, IReadOnlyList<CodeCommit> Commits);

    /// <summary>One move of the default branch: the range it moved by, when, in unix seconds, and what git said of it.</summary>
    private sealed record Move(string Range, long At, string Said);
}
