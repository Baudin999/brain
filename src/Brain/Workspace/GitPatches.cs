using System.Text.RegularExpressions;

namespace Brain.Workspace;

/// <summary>
/// A file's patch with every line of the file in it, read from what git prints: the options every such diff is asked
/// with, and the lines after its hunk head. A patch over the reader's 2 MB limit has no lines, as a binary file has none.
/// </summary>
internal static partial class GitPatches
{
    /// <summary>The options of a diff that <see cref="Read"/> reads: context enough to hold the whole file, and no config of the user's own.</summary>
    public static readonly string[] Options = ["-p", "-U999999", "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames"];

    /// <summary>The patch of the file at <paramref name="path"/> in <paramref name="output"/>, each line same, added or removed.</summary>
    public static GitPatch Read(string path, string output)
    {
        if (output.Length > ProjectFiles.MaxText)
        {
            return new GitPatch(path, ProjectFiles.TooLarge, []);
        }

        // With the whole file as context, a patch has one hunk, and its head comes before it.
        var printed = output.Split('\n');
        var head = Array.FindIndex(printed, (line) => HunkHead().IsMatch(line));
        if (head < 0)
        {
            return new GitPatch(path, NoLines(printed), []);
        }

        var lines = new List<GitPatchLine>();
        foreach (var line in printed.Skip(head + 1))
        {
            if (KindOf(line) is { } kind)
            {
                lines.Add(new GitPatchLine(kind, line[1..]));
            }
        }

        return new GitPatch(path, null, lines);
    }

    /// <summary>Why a patch without a hunk has no lines: a binary file; null for one whose lines did not change.</summary>
    private static string? NoLines(string[] printed)
    {
        if (Array.Exists(printed, (line) => line.StartsWith("Binary files ", StringComparison.Ordinal)))
        {
            return ProjectFiles.Binary;
        }

        return null;
    }

    /// <summary>The kind of a hunk's line by its first character; null for git's note that a file ends without a new line.</summary>
    private static string? KindOf(string line)
    {
        if (line.StartsWith('+'))
        {
            return "added";
        }

        if (line.StartsWith('-'))
        {
            return "removed";
        }

        if (line.StartsWith(' '))
        {
            return "same";
        }

        return null;
    }

    [GeneratedRegex(@"^@@ -\d+(?:,\d+)? \+\d+(?:,\d+)? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHead();
}
