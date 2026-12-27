using Brain.Windows;

namespace Brain.Workspace;

/// <summary>A watch over a folder and all under it through the system's file events, inotify on Linux, and never by polling.</summary>
internal static class FolderWatch
{
    /// <summary>
    /// Watches <paramref name="folder"/>: <paramref name="changed"/> hears the full path of each file or folder that
    /// changed, came or went, and <paramref name="lost"/> that the system lost some. The start is a record; a watch the
    /// system refuses is a refused record and null.
    /// </summary>
    public static FileSystemWatcher? Start(string folder, Records records, Action<string> changed, Action lost)
    {
        try
        {
            return records.Time("watch", "start " + folder, null, () => Open(folder, changed, lost));
        }
        catch (BrainException)
        {
            // The record says the watch was refused.
            return null;
        }
    }

    private static FileSystemWatcher Open(string folder, Action<string> changed, Action lost)
    {
        var watching = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024,
        };
        try
        {
            watching.Changed += (_, change) => changed(change.FullPath);
            watching.Created += (_, change) => changed(change.FullPath);
            watching.Deleted += (_, change) => changed(change.FullPath);
            watching.Renamed += (_, change) =>
            {
                changed(change.OldFullPath);
                changed(change.FullPath);
            };
            watching.Error += (_, _) => lost();
            watching.EnableRaisingEvents = true;
            return watching;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The machine is out of inotify watches, or the folder shut.
            watching.Dispose();
            throw new BrainException($"the workspace cannot watch {folder}: {error.Message}");
        }
    }
}

/// <summary>What a change to a file of a git folder says: that a ref moved, or that what is uncommitted may have. A lock says nothing.</summary>
internal static class GitFiles
{
    private const string Index = "index";

    /// <summary>The files that hold refs, besides each under refs/ and reftable/.</summary>
    private static readonly HashSet<string> Refs = new(["HEAD", "packed-refs"], StringComparer.Ordinal);

    /// <summary>True when <paramref name="path"/>, in the git folder <paramref name="dir"/>, holds a ref: a branch, a worktree's HEAD or the packed ones.</summary>
    public static bool IsRef(string dir, string path)
    {
        if (IsLock(path))
        {
            return false;
        }

        if (Refs.Contains(Path.GetFileName(path)))
        {
            return true;
        }

        var inDir = Path.GetRelativePath(dir, path).Replace(Path.DirectorySeparatorChar, '/');
        return inDir.StartsWith("refs/", StringComparison.Ordinal) || inDir.StartsWith("reftable/", StringComparison.Ordinal);
    }

    /// <summary>True when <paramref name="path"/>, in the git folder <paramref name="dir"/>, is an index or holds a ref: what the status is read from.</summary>
    public static bool IsState(string dir, string path) => Path.GetFileName(path) == Index || IsRef(dir, path);

    private static bool IsLock(string path) => path.EndsWith(".lock", StringComparison.Ordinal);
}
