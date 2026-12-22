namespace Brain.Installing;

/// <summary>
/// The one question <c>brain uninstall</c> asks, on <paramref name="prompts"/>, answered by a line of
/// <paramref name="input"/>. With <paramref name="yes"/> it takes its yes, says so on <paramref name="output"/> and reads
/// nothing. Without a terminal, an answer that never comes counts as no.
/// </summary>
internal sealed class Choices(TextReader input, TextWriter output, TextWriter prompts, bool yes)
{
    /// <summary>True on y or yes; anything else, or no answer, is no.</summary>
    public bool Confirm(string question)
    {
        if (yes)
        {
            output.WriteLine(question + " yes (--yes)");
            return true;
        }

        prompts.Write(question + " [y/N] ");
        var answer = (input.ReadLine() ?? string.Empty).Trim().ToLowerInvariant();
        return answer is "y" or "yes";
    }
}
