namespace Brain.Code;

/// <summary>
/// Which lines of a transcript are prompts the agent was given: the user's words, the brief a sent agent starts with, or
/// a message another agent sent it, as a validator's findings reach its builder. A tool's result is no prompt, and no
/// note Claude Code wrote for the model is one.
/// </summary>
internal static class PromptLines
{
    /// <summary>The line is a prompt.</summary>
    public static bool Is(UsageLine line)
    {
        if (line.Type != "user" || line.IsCompactSummary == true)
        {
            return false;
        }

        if (line.Message is null || !ContentWords.Held(line.Message.Content))
        {
            return false;
        }

        return line.IsMeta != true || line.Origin?.Kind == "peer";
    }
}
