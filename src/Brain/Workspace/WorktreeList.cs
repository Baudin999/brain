using Brain.Windows;

namespace Brain.Workspace;

/// <summary>
/// One checkout of a repo as git lists it: its folder, the commit it is on, its branch or none when it is on no branch,
/// and whether it is the primary checkout, the first git lists. A worktree in the middle of a rebase is on the branch
/// it rebases, though git calls it detached until the rebase ends.
/// </summary>
internal sealed record Checkout(string Path, string Head, string? Branch, bool Primary);

/// <summary>The checkouts of a repo, the primary one first, asked of <c>git worktree list</c>.</summary>
internal static class WorktreeList
{
    private const string PathLine = "worktree ";
    private const string HeadLine = "HEAD ";
    private const string BranchLine = "branch refs/heads/";
    private const string Heads = "refs/heads/";
    private const string GitDirLine = "gitdir: ";

    /// <summary>The folders a rebase under way keeps in a checkout's git folder; each names the branch it rebases.</summary>
    private static readonly string[] Rebasing = ["rebase-merge", "rebase-apply"];

    /// <summary>Every checkout of the repo <paramref name="folder"/> is in; null when git cannot tell.</summary>
    // navarone: 0000331
    public static IReadOnlyList<Checkout>? Read(string folder, Records records)
    {
        var run = records.Time("git", "worktree list", null, () => Git.Run(folder, "worktree", "list", "--porcelain"));
        if (!run.Ok)
        {
            return null;
        }

        var checkouts = new List<Checkout>();
        foreach (var listed in run.Output.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            checkouts.Add(One(listed.Split('\n'), checkouts.Count == 0));
        }

        return checkouts;
    }

    private static Checkout One(string[] lines, bool primary)
    {
        var path = Value(lines, PathLine) ?? string.Empty;
        var head = Value(lines, HeadLine) ?? string.Empty;
        var branch = Value(lines, BranchLine) ?? RebasedBranch(path);
        return new Checkout(path, head, branch, primary);
    }

    private static string? Value(string[] lines, string lead)
    {
        var line = Array.Find(lines, (one) => one.StartsWith(lead, StringComparison.Ordinal));
        return line?[lead.Length..];
    }

    /// <summary>The branch the checkout at <paramref name="path"/> is rebasing; null when no rebase is under way there.</summary>
    private static string? RebasedBranch(string path)
    {
        var gitDir = GitDir(path);
        foreach (var rebase in Rebasing)
        {
            var name = Text(Path.Combine(gitDir, rebase, "head-name"));
            if (name is not null && name.StartsWith(Heads, StringComparison.Ordinal))
            {
                return name[Heads.Length..];
            }
        }

        return null;
    }

    /// <summary>The git folder of the checkout at <paramref name="path"/>: its own <c>.git</c>, or the folder its <c>.git</c> file names.</summary>
    private static string GitDir(string path)
    {
        var git = Path.Combine(path, ".git");
        var named = Text(git);
        if (named is null || !named.StartsWith(GitDirLine, StringComparison.Ordinal))
        {
            return git;
        }

        return Path.GetFullPath(named[GitDirLine.Length..], path);
    }

    /// <summary>The text of the file at <paramref name="path"/>; null when there is none, as once the rebase that wrote it ended.</summary>
    private static string? Text(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (IOException)
        {
            return null;
        }
    }
}
