using System.Text.Json;
using Brain.Serving;

namespace Brain.Workspace;

/// <summary>
/// What brain saw of one repo's branches and worktrees, a file in the data repo's <c>railroad/</c> named by the hash of
/// the git folder every worktree of the repo shares, so they share the record. git keeps none of it once a branch is
/// deleted, so the record cannot be rebuilt and lies outside <c>cache/</c>; the folder ignores itself in git and never
/// leaves the machine. Two servers may write it, so a change is made under a lock file, on what the file then holds.
/// </summary>
internal sealed class RepoRecord
{
    public const string Folder = "railroad";

    private const int LockTries = 100;
    private static readonly TimeSpan LockWait = TimeSpan.FromMilliseconds(20);

    private readonly string file;

    public RepoRecord(string home, string commonDir)
    {
        Directory = Path.Combine(home, Folder);
        file = Path.Combine(Directory, WorkspaceServer.Id(commonDir) + ".json");
    }

    /// <summary>The folder the record lies in, which a watch of it needs.</summary>
    public string Directory { get; }

    /// <summary>Makes the record's folder, which ignores itself in git, when it is not there yet.</summary>
    public void Make() => PerfFolder.Make(Directory);

    /// <summary>Whether <paramref name="path"/> is the record's file.</summary>
    public bool Is(string path) => path == file;

    /// <summary>What the record holds; nothing before its first write, or when it cannot be read.</summary>
    public RepoLives Read()
    {
        if (!File.Exists(file))
        {
            return RepoLives.None;
        }

        try
        {
            var lives = JsonSerializer.Deserialize(File.ReadAllText(file), RepoLivesJson.Default.RepoLives);
            if (lives?.Branches is null || lives.Worktrees is null)
            {
                return RepoLives.None;
            }

            return lives;
        }
        catch (JsonException)
        {
            return RepoLives.None;
        }
    }

    /// <summary>
    /// Puts what <paramref name="change"/> makes of the record in its place, and writes nothing when it stays the same. A
    /// file that cannot be read is kept beside the new one, since nothing can rebuild it.
    /// </summary>
    public void Update(Func<RepoLives, RepoLives> change)
    {
        Make();
        using var held = Lock();
        var before = Read();
        var after = change(before);
        if (Text(after) == Text(before))
        {
            return;
        }

        if (before == RepoLives.None && File.Exists(file))
        {
            File.Move(file, file + ".unreadable", overwrite: true);
        }

        AtomicFile.Write(file, Text(after));
    }

    private static string Text(RepoLives lives) => JsonSerializer.Serialize(lives, RepoLivesJson.Default.RepoLives);

    private FileStream Lock()
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                return new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (tries < LockTries)
            {
                Thread.Sleep(LockWait);
            }
        }
    }
}
