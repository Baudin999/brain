using Brain.Windows;

namespace Brain.Workspace;

/// <summary>
/// Watches a workspace's folder through the system's file events, inotify on Linux, and never by polling. The paths that
/// change within 50 ms of the first go out together, each as its path from the root. A change inside a git folder is not
/// the workspace's file: one to git's index, HEAD or a ref says only that git moved, as a stage, a commit or a push moves
/// it. A git folder outside the root, as a worktree's common one, is watched beside it, and so is the repo's record of its
/// branches and worktrees, whose change says git moved. When the system loses events, or more than 500 paths change at
/// once, the batch says all. Each batch is a record.
/// </summary>
internal sealed class RootWatch : IDisposable
{
    public const int MaxPaths = 500;
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(50);

    private readonly Lock gate = new();
    private readonly ProjectFiles files;
    private readonly IReadOnlyList<string> gitDirs;
    private readonly RepoRecord? record;
    private readonly Records records;
    private readonly Action<Changes> changed;
    private readonly ITimer flush;

    /// <summary>The watches, null for one the system refused: the workspace still reads, showing no change there.</summary>
    private readonly List<FileSystemWatcher?> watchers = [];
    private readonly HashSet<string> paths = new(StringComparer.Ordinal);
    private bool all;
    private bool git;
    private bool pending;

    // navarone: 0000330
    public RootWatch(ProjectFiles files, IReadOnlyList<string> gitDirs, RepoRecord? record, Records records, TimeProvider time, Action<Changes> changed)
    {
        this.files = files;
        this.gitDirs = gitDirs;
        this.record = record;
        this.records = records;
        this.changed = changed;
        flush = time.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Watch(files.Root);
        foreach (var dir in gitDirs.Where((dir) => !Inside(dir, files.Root)))
        {
            Watch(dir);
        }

        if (record is not null && !Inside(record.Directory, files.Root))
        {
            record.Make();
            Watch(record.Directory);
        }
    }

    private void Watch(string folder) => watchers.Add(FolderWatch.Start(folder, records, Note, Lost));

    private static bool Inside(string full, string folder) =>
        full == folder || full.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private void Note(string full)
    {
        if (record is not null && Inside(full, record.Directory))
        {
            NoteRecord(full, record);
            return;
        }

        var dir = gitDirs.FirstOrDefault((one) => Inside(full, one));
        if (dir is not null)
        {
            NoteGit(full, dir);
            return;
        }

        var path = files.Relative(full);
        if (path == ".git" || path.StartsWith(".git/", StringComparison.Ordinal))
        {
            return;
        }

        lock (gate)
        {
            paths.Add(path);
            Schedule();
        }
    }

    /// <summary>Notes that git moved when <paramref name="full"/>, in the git folder <paramref name="dir"/>, is its index, HEAD or a ref; a lock is not.</summary>
    private void NoteGit(string full, string dir)
    {
        if (GitFiles.IsState(dir, full))
        {
            GitMoved();
        }
    }

    /// <summary>Notes that git moved when <paramref name="full"/> is the repo's own record, which says what became of a branch.</summary>
    private void NoteRecord(string full, RepoRecord own)
    {
        if (own.Is(full))
        {
            GitMoved();
        }
    }

    private void GitMoved()
    {
        lock (gate)
        {
            git = true;
            Schedule();
        }
    }

    private void Lost()
    {
        lock (gate)
        {
            all = true;
            Schedule();
        }
    }

    /// <summary>Sends the batch 50 ms after its first change, so a burst of changes goes out as one.</summary>
    private void Schedule()
    {
        if (pending)
        {
            return;
        }

        pending = true;
        flush.Change(Settle, Timeout.InfiniteTimeSpan);
    }

    private void Flush()
    {
        Changes batch;
        lock (gate)
        {
            var whole = all || paths.Count > MaxPaths;
            batch = new Changes(whole ? [] : [.. paths.Order(StringComparer.Ordinal)], whole, git);
            paths.Clear();
            all = false;
            git = false;
            pending = false;
        }

        var args = batch.All ? "all" : $"{batch.Paths.Count} paths";
        if (batch.Git)
        {
            args += " and git";
        }

        records.Time("watch", args, null, () =>
        {
            changed(batch);
            return true;
        });
    }

    public void Dispose()
    {
        foreach (var watcher in watchers)
        {
            watcher?.Dispose();
        }

        flush.Dispose();
    }
}
