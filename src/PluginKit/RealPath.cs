namespace Brain.PluginKit;

/// <summary>Where a path really leads, so two paths of one file are known as one.</summary>
internal static class RealPath
{
    private const int MostLinks = 40;

    /// <summary>
    /// <paramref name="path"/> with every symlink in it followed, those of its directories included. A part that does
    /// not exist stays as it is written. Links that lead round in a circle fail.
    /// </summary>
    public static string Of(string path) => Follow(Path.GetFullPath(path), 0);

    private static string Follow(string path, int links)
    {
        if (links > MostLinks)
        {
            throw new IOException($"{path} leads through too many symlinks");
        }

        var parent = Path.GetDirectoryName(path);
        if (parent is null)
        {
            return path;
        }

        var real = Path.Combine(Follow(parent, links), Path.GetFileName(path));
        var target = new FileInfo(real).LinkTarget;
        if (target is null)
        {
            return real;
        }

        var directory = Path.GetDirectoryName(real)!;
        return Follow(Path.GetFullPath(target, directory), links + 1);
    }
}
