namespace Brain.Slack;

/// <summary>A failure the user or the agent can act on. Its message is told as it is, never as a stack trace, and never holds the token.</summary>
internal sealed class SlackException : Exception
{
    public SlackException()
    {
    }

    public SlackException(string message)
        : base(message)
    {
    }

    public SlackException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>The failure of <paramref name="message"/> that <paramref name="inner"/> caused.</summary>
    public static SlackException Because(string message, Exception inner) => new(message, inner);

    /// <summary>The error code Slack answered with, such as <c>channel_not_found</c>, or null when it named none.</summary>
    public string? SlackError { get; init; }

    /// <summary>True when the workspace has no login that works, no token or one Slack refused: it needs a login again.</summary>
    public bool LoggedOut { get; init; }
}
