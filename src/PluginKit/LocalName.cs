using System.Text.RegularExpressions;

namespace Brain.PluginKit;

/// <summary>
/// The name the user gives one account or workspace at login. It is lowercase-hyphenated, so it is always one plain file
/// name and a valid part of a connector's scheme.
/// </summary>
internal static partial class LocalName
{
    public static bool IsValid(string name) => LowercaseHyphenated().IsMatch(name);

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex LowercaseHyphenated();
}
