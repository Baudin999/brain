namespace Brain.Gmail;

/// <summary>A failure the user or the agent can act on. Its message is told as it is, never as a stack trace.</summary>
internal sealed class GmailException : Exception
{
    public GmailException()
    {
    }

    public GmailException(string message)
        : base(message)
    {
    }

    public GmailException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>The error code Google's token endpoint answered with, such as <c>invalid_grant</c>, or null.</summary>
    public string? GoogleError { get; init; }
}
