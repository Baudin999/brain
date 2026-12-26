using Brain.PluginKit;

namespace Brain.Gmail;

/// <summary>
/// The directory that held the accounts before the store's own, <paramref name="own"/>, seen apart from it: a file the
/// two share through a symlink, of the directory or of the file alone, is the store's and is never listed here. So
/// nothing that moves or removes a former file can take the store's only copy.
/// </summary>
internal sealed class FormerFiles(PrivateFiles own, string directory)
{
    private readonly PrivateFiles files = new(directory);

    public string Directory => files.Directory;

    public string PathOf(string name) => files.PathOf(name);

    public bool Has(string name) => files.Has(name) && IsApart(files.PathOf(name));

    /// <summary>The name of every account file, sorted.</summary>
    public IReadOnlyList<string> Names() => [.. files.Names().Where(Has)];

    /// <summary>The path of everything that is no account's file, sorted.</summary>
    public IReadOnlyList<string> Others() => [.. files.Others().Where(IsApart)];

    /// <summary>Removes the directory when nothing is left in it.</summary>
    public void RemoveWhenEmpty()
    {
        if (RealPath.Of(files.Directory) == RealPath.Of(own.Directory))
        {
            return;
        }

        files.RemoveWhenEmpty();
    }

    public void Write(string name, string text) => files.Write(name, text);

    private bool IsApart(string path)
    {
        var shared = Path.Combine(own.Directory, Path.GetFileName(path));
        return RealPath.Of(path) != RealPath.Of(shared);
    }
}
