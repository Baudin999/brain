using System.Text.RegularExpressions;
using Brain.Windows;

namespace Brain.Workspace;

/// <summary>
/// Records the branches and worktrees of a repo as they come and go, and the rebases of its branches, in the repo's
/// <see cref="RepoRecord"/>, while brain code is open on a project in it. It watches the git folder the worktrees share
/// and never polls: 50 ms after git moved it looks at what is there and compares it with the record. What it sees go
/// after a good look went just now, and takes that time. What was already gone at its first look, or at the first after
/// one that failed, went while nothing watched, and has no time; so has a worktree whose folder is gone while git still lists it, since only git's own
/// removal is seen. The time of a branch's creation and of its rebases is git's own, from the branch's reflog.
/// </summary>
internal sealed partial class RepoRecorder : IDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(50);

    private readonly Lock gate = new();
    private readonly string repo;
    private readonly RepoRecord record;
    private readonly Records records;
    private readonly TimeProvider time;
    private readonly GitCalls calls;
    private readonly ITimer looking;
    private readonly FileSystemWatcher? watch;
    private int due;

    /// <summary>Whether the last look saw what git has, so what is gone at the next went in between.</summary>
    private bool looked;
    private bool ended;

    private RepoRecorder(string repo, string commonDir, RepoRecord record, Records records, TimeProvider time)
    {
        this.repo = repo;
        this.record = record;
        this.records = records;
        this.time = time;
        calls = new GitCalls(repo, records);
        looking = time.CreateTimer(_ => Look(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        watch = FolderWatch.Start(commonDir, records, (path) => Moved(commonDir, path), Soon);
        looking.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    /// <summary>A recorder of the repo <paramref name="folder"/> is in, which looks once at its start; null when it is in none.</summary>
    // navarone: 0000329
    public static RepoRecorder? Start(string home, string folder, Records records, TimeProvider time)
    {
        var run = new GitCalls(folder, records).Try("common dir", "rev-parse", "--path-format=absolute", "--git-common-dir");
        if (!run.Ok)
        {
            return null;
        }

        var commonDir = Path.TrimEndingDirectorySeparator(run.Output.Trim());
        return new RepoRecorder(folder, commonDir, new RepoRecord(home, commonDir), records, time);
    }

    public void Dispose()
    {
        watch?.Dispose();
        looking.Dispose();
        lock (gate)
        {
            ended = true;
        }
    }

    private void Moved(string commonDir, string path)
    {
        if (GitFiles.IsRef(commonDir, path))
        {
            Soon();
        }
    }

    /// <summary>Looks 50 ms after the first of a burst of changes; a change that comes while a look runs asks for another.</summary>
    private void Soon()
    {
        if (Interlocked.Exchange(ref due, 1) == 0)
        {
            looking.Change(Settle, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Compares what git has now with the record. A look that fails is a record of its own, and the next one is a first
    /// look again: what it finds gone may have gone at any time since the last good one.
    /// </summary>
    private void Look()
    {
        lock (gate)
        {
            if (ended)
            {
                return;
            }

            Volatile.Write(ref due, 0);
            var saw = false;
            try
            {
                saw = records.Time("railroad", "look", null, See);
            }
            catch (Exception error) when (error is BrainException or IOException or UnauthorizedAccessException)
            {
                // The record says the look failed.
            }

            looked = saw;
        }
    }

    /// <summary>Brings the record up to what git has now; false when git could not tell, which says nothing is gone.</summary>
    private bool See()
    {
        var refs = calls.Try("for-each-ref refs/heads", "for-each-ref", "--format=%(refname:lstrip=2)%00%(objectname)", "refs/heads");
        if (!refs.Ok || WorktreeList.Read(repo, records) is not { } checkouts)
        {
            return false;
        }

        var tips = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in refs.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0', 2);
            tips[parts[0]] = parts[1];
        }

        DateTimeOffset? now = null;
        if (looked)
        {
            now = time.GetUtcNow();
        }

        var defaultBranch = Reflog.DefaultBranch(repo, checkouts, records);
        record.Update((lives) => new RepoLives(
            Branches(lives.Branches, tips, defaultBranch, now),
            Worktrees(lives.Worktrees, checkouts, defaultBranch, now)));
        return true;
    }

    /// <summary>The branches' lives brought up to <paramref name="tips"/>: what is new begins, what moved is read again, and what is gone ends at <paramref name="now"/>.</summary>
    private List<BranchLife> Branches(IReadOnlyList<BranchLife> known, Dictionary<string, string> tips, string? defaultBranch, DateTimeOffset? now)
    {
        var lives = new List<BranchLife>();
        var living = new HashSet<string>(StringComparer.Ordinal);
        foreach (var life in known)
        {
            if (life.Deleted)
            {
                lives.Add(life);
                continue;
            }

            if (!tips.TryGetValue(life.Name, out var tip))
            {
                lives.Add(Ended(life, defaultBranch, now));
                continue;
            }

            if (tip == life.Tip)
            {
                living.Add(life.Name);
                lives.Add(life);
                continue;
            }

            var read = Life(life.Name, tip, null);
            if (read.Created is not null && life.Created is not null && read.Created > life.Created)
            {
                // The name was deleted and used again between two looks: when it went, nothing saw.
                lives.Add(Ended(life, defaultBranch, null));
                continue;
            }

            living.Add(life.Name);
            lives.Add(life with { Tip = tip, Rebases = [.. life.Rebases.Union(read.Rebases)] });
        }

        foreach (var (name, tip) in tips)
        {
            if (!living.Contains(name))
            {
                lives.Add(Life(name, tip, now));
            }
        }

        return lives;
    }

    private BranchLife Ended(BranchLife life, string? defaultBranch, DateTimeOffset? at) =>
        life with { Deleted = true, DeletedAt = at, Base = Base(defaultBranch, life.Tip) };

    /// <summary>A branch as its reflog tells it: when it was created, or <paramref name="seen"/> when the reflog does not say, and its rebases.</summary>
    private BranchLife Life(string name, string tip, DateTimeOffset? seen)
    {
        var created = seen;
        var rebases = new List<Rebase>();
        foreach (var entry in Reflog.Entries(repo, name, Reflog.Full, records).Reverse())
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(entry.At);
            if (entry.Said.StartsWith("branch: Created from ", StringComparison.Ordinal))
            {
                created = at;
            }

            if (RebaseEnd().Match(entry.Said) is { Success: true } ended)
            {
                rebases.Add(new Rebase(at, ended.Groups["onto"].Value));
            }
        }

        return new BranchLife(name, tip, created, rebases);
    }

    /// <summary>The worktrees' lives brought up to <paramref name="checkouts"/>, but for the primary checkout, which is no worktree of a branch's own.</summary>
    private List<WorktreeLife> Worktrees(IReadOnlyList<WorktreeLife> known, IReadOnlyList<Checkout> checkouts, string? defaultBranch, DateTimeOffset? now)
    {
        var listed = checkouts.Where((one) => !one.Primary).ToDictionary((one) => one.Path, StringComparer.Ordinal);
        var lives = new List<WorktreeLife>();
        var living = new HashSet<string>(StringComparer.Ordinal);
        foreach (var life in known)
        {
            if (life.Deleted)
            {
                lives.Add(life);
                continue;
            }

            if (!listed.TryGetValue(life.Path, out var checkout))
            {
                lives.Add(life with { Deleted = true, DeletedAt = now, Base = Base(defaultBranch, life.Head) });
                continue;
            }

            living.Add(life.Path);
            if (!Directory.Exists(life.Path))
            {
                lives.Add(life with { Deleted = true, DeletedAt = null, Base = Base(defaultBranch, life.Head) });
                continue;
            }

            lives.Add(life with { Branch = checkout.Branch, Head = checkout.Head });
        }

        foreach (var checkout in listed.Values)
        {
            if (!living.Contains(checkout.Path) && Directory.Exists(checkout.Path))
            {
                lives.Add(new WorktreeLife(checkout.Path, checkout.Branch, checkout.Head, now));
            }
        }

        return lives;
    }

    /// <summary>Where <paramref name="tip"/> left the default branch, asked while its commits are there; null when git cannot tell.</summary>
    private string? Base(string? defaultBranch, string tip)
    {
        if (defaultBranch is null)
        {
            return null;
        }

        var run = calls.Try("merge-base " + tip, "merge-base", "refs/heads/" + defaultBranch, tip);
        if (!run.Ok)
        {
            return null;
        }

        return run.Output.Trim();
    }

    /// <summary>What git writes in a branch's reflog as a rebase ends: <c>rebase (finish): refs/heads/lens onto 3f2a…</c>, or as older gits write it.</summary>
    [GeneratedRegex(@"^rebase\b.*\bfinish(?:ed)?\b.*: \S+ onto (?<onto>[0-9a-f]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex RebaseEnd();
}
