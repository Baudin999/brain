using System.Globalization;
using System.Text;

namespace Brain.Plugins;

/// <summary>
/// Text from an outside source, such as mail or Slack, made printable. A subject, a sender or a message is untrusted and
/// goes to a terminal: a control character could move the cursor or recolour the screen, and a format character, such as a
/// right-to-left override, could make a line read as another. Each becomes a space, and runs of spaces become one.
/// </summary>
internal static class OutsideText
{
    public static string Line(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var line = new StringBuilder(text.Length);
        var gap = false;
        foreach (var character in text)
        {
            var blank = char.IsWhiteSpace(character) || Hidden(character);
            if (blank)
            {
                gap = line.Length > 0;
                continue;
            }

            if (gap)
            {
                line.Append(' ');
                gap = false;
            }

            line.Append(character);
        }

        return line.ToString();
    }

    /// <summary>Each line of <paramref name="text"/>, printable, so its line breaks are the only ones a reader sees.</summary>
    public static IEnumerable<string> Lines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.ReplaceLineEndings("\n").Split('\n').Select(Line);
    }

    private static bool Hidden(char character)
    {
        var category = CharUnicodeInfo.GetUnicodeCategory(character);
        return category is UnicodeCategory.Control or UnicodeCategory.Format;
    }
}
