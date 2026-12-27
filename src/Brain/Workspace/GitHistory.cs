using System.Globalization;
using System.Text.RegularExpressions;

namespace Brain.Workspace;

/// <summary>
/// The changes a repo's commits hold, over the whole repo: a commit against its first parent, or against any earlier
/// commit, which reads a lane as one change. It only reads. A commit is named by its hash and by nothing else.
/// </summary>
internal sealed partial class GitHistory(GitCalls calls)
{
    private const string Literal = ":(top,literal)";

    /// <summary>What <paramref name="to"/> changed since <paramref name="from"/>, or since its first parent when that is null.</summary>
    public GitChange Change(string? from, string to)
    {
        RefuseUnlessHash(to);
        var shown = calls.Run("show " + to, WorkspaceGit.StatusBudget, "could not read " + to, "show", "-s", "--no-show-signature", "--format=%H%x00%P%x00%an%x00%ct%x00%B", to);
        var parts = shown.Output.Split('\0', 5);
        var since = from ?? FirstParent(parts[1]);
        var listed = calls.Run("diff-tree " + to, WorkspaceGit.StatusBudget, "could not list the files of " + to, [.. Compared(since, to), "-z", "--name-status", "--no-renames"]);
        var files = ReadFiles(listed.Output);
        var at = DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[3], CultureInfo.InvariantCulture));
        var cut = files.Count > ProjectFiles.MaxFiles;
        return new GitChange(parts[0], since, parts[2], at, parts[4].Trim(), [.. files.Take(ProjectFiles.MaxFiles)], cut);
    }

    /// <summary>The patch of the file at <paramref name="path"/>, from the repo's top, between the two commits a <see cref="Change"/> compared.</summary>
    public GitPatch Patch(string? from, string to, string path)
    {
        RefuseUnlessHash(to);
        var run = calls.Run($"diff-tree {to} {path}", WorkspaceGit.DiffBudget, "could not diff " + path, [.. Compared(from, to), .. GitPatches.Options, "--", Literal + path]);
        return GitPatches.Read(path, run.Output);
    }

    /// <summary>diff-tree over <paramref name="to"/> since <paramref name="from"/>, or over all of it when it has no parent.</summary>
    private static string[] Compared(string? from, string to)
    {
        if (from is null)
        {
            return ["diff-tree", "-r", "--no-commit-id", "--root", to];
        }

        RefuseUnlessHash(from);
        return ["diff-tree", "-r", "--no-commit-id", from, to];
    }

    private static string? FirstParent(string parents)
    {
        if (parents.Length == 0)
        {
            return null;
        }

        return parents.Split(' ')[0];
    }

    private static List<GitChangedFile> ReadFiles(string output)
    {
        var fields = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var files = new List<GitChangedFile>();
        for (var at = 0; at + 1 < fields.Length; at += 2)
        {
            files.Add(new GitChangedFile(fields[at + 1], State(fields[at])));
        }

        return files;
    }

    private static string State(string letter) => letter switch
    {
        "A" => WorkspaceGit.Added,
        "D" => WorkspaceGit.Deleted,
        _ => WorkspaceGit.Changed,
    };

    /// <summary>Refuses a name that is no hash, so a call can hand git no option and no other revision.</summary>
    private static void RefuseUnlessHash(string name)
    {
        if (!Hash().IsMatch(name))
        {
            throw new BrainException($"{name} is no commit's hash");
        }
    }

    [GeneratedRegex(@"\A[0-9a-f]{4,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Hash();
}
