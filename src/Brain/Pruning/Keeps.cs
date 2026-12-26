using System.Globalization;

namespace Brain.Pruning;

/// <summary>
/// One keep of a node: the user looked at it in prune and said it holds. For now, it stays out of the queue until prune
/// runs again for its scope; don't nag, until the day in <see cref="Until"/>, after which it comes back.
/// </summary>
internal sealed record PruneKeep(string Slug, string Mode, DateOnly Kept, DateOnly? Until)
{
    public const string ForNow = "for-now";
    public const string DontNag = "dont-nag";

    public static bool IsMode(string? mode) => mode is ForNow or DontNag;

    /// <summary>True while it keeps its node out of the queue on <paramref name="today"/>, until prune runs again.</summary>
    public bool Holds(DateOnly today) => Mode == ForNow || Until > today;
}

/// <summary>
/// The keeps of one scope's prune: the user's decisions, so they are committed in the scope, in <c>keeps.tsv</c> of its
/// prune folder, a project's in its <c>docs/brain/prune</c>, personal's and global's in the data repo's
/// <c>prune/personal</c> and <c>prune/global</c>. A line is a slug, its mode, the day it was kept and, for don't nag, the
/// day it comes back.
/// </summary>
internal static class Keeps
{
    public const string FileName = "keeps.tsv";
    private const string Header = "slug\tmode\tkept\tuntil";
    private const string NoDay = "-";
    private const char Tab = '\t';
    private const int Columns = 4;
    private const int ModeColumn = 1;
    private const int KeptColumn = 2;
    private const int UntilColumn = 3;
    private const int ProjectMonths = 3;
    private const int GlobalMonths = 6;
    private const int PersonalMonths = 12;

    public static string PathOf(ScopePlace place) => Path.Combine(place.Dir, FileName);

    /// <summary>How long a don't nag keeps a node out: a project's code moves fastest, the user slowest.</summary>
    public static int NagMonths(ScopePlace place) =>
        place.Kind switch
        {
            ScopeNames.Personal => PersonalMonths,
            ScopeNames.Global => GlobalMonths,
            _ => ProjectMonths,
        };

    /// <summary>Every keep of the scope, a line that does not read left out.</summary>
    public static IReadOnlyList<PruneKeep> Read(ScopePlace place)
    {
        var path = PathOf(place);
        if (!File.Exists(path))
        {
            return [];
        }

        return [.. File.ReadLines(path).Skip(1).Select(Parse).OfType<PruneKeep>()];
    }

    /// <summary>
    /// Writes the scope's keeps and commits the file alone in the scope's repo with <paramref name="message"/>. Returns why
    /// it is not committed, or null when it is or nothing changed.
    /// </summary>
    public static string? Save(ScopePlace place, IReadOnlyList<PruneKeep> keeps, string message)
    {
        Directory.CreateDirectory(place.Dir);
        var path = PathOf(place);
        var lines = keeps.Select(Line).Prepend(Header);
        AtomicFile.Write(path, string.Join(NodeSyntax.NewLine, lines) + NodeSyntax.NewLine);
        if (Git.Place(path) is not { } file)
        {
            return $"{path} is in no git repo";
        }

        try
        {
            Git.CommitFiles(file.Repo, [file.Path], message);
            return null;
        }
        catch (BrainException refusal)
        {
            return refusal.Message;
        }
    }

    private static string Line(PruneKeep keep)
    {
        var kept = keep.Kept.ToString(FieldNames.DateFormat, CultureInfo.InvariantCulture);
        var until = keep.Until?.ToString(FieldNames.DateFormat, CultureInfo.InvariantCulture) ?? NoDay;
        return string.Join(Tab, keep.Slug, keep.Mode, kept, until);
    }

    private static PruneKeep? Parse(string line)
    {
        var cells = line.Split(Tab);
        if (cells.Length != Columns || !Slugs.IsValid(cells[0]) || !PruneKeep.IsMode(cells[ModeColumn]))
        {
            return null;
        }

        if (Day(cells[KeptColumn]) is not { } kept)
        {
            return null;
        }

        return new PruneKeep(cells[0], cells[ModeColumn], kept, Day(cells[UntilColumn]));
    }

    private static DateOnly? Day(string text) =>
        DateOnly.TryParseExact(text, FieldNames.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
