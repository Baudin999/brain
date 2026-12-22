namespace Brain;

/// <summary>
/// What a checkout of brain is, and where its builds go: a folder with the harness and the bin/brain launcher, its CLI
/// published in cache/publish and the embedding models in cache/model beside it.
/// </summary>
internal static class CheckoutLayout
{
    public const string Publish = "cache/publish";
    public const string Models = "cache/model";
    public const string Plugins = "cache/plugins";

    /// <summary>True when <paramref name="dir"/> is a checkout of brain: it holds the harness and the launcher.</summary>
    public static bool Holds(string dir) =>
        Directory.Exists(Path.Combine(dir, "harness")) && File.Exists(Path.Combine(dir, "bin", "brain"));

    /// <summary>The nearest checkout at or above <paramref name="from"/>; null when it lies in none.</summary>
    public static string? Above(string from)
    {
        for (var dir = Path.GetFullPath(from); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (Holds(dir))
            {
                return Path.TrimEndingDirectorySeparator(dir);
            }
        }

        return null;
    }

    /// <summary>The embedding models' directory of <paramref name="checkout"/>.</summary>
    public static string ModelsOf(string checkout) => Path.Combine(checkout, Models);
}
