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

    /// <summary>The failure of <paramref name="message"/> that <paramref name="inner"/> caused.</summary>
    public static GmailException Because(string message, Exception inner) => new(message, inner);

    /// <summary>The error code Google's token endpoint answered with, such as <c>invalid_grant</c>, or null.</summary>
    public string? GoogleError { get; init; }

    /// <summary>
    /// Why Gmail refused a call, from the reason its error names, such as <c>SERVICE_DISABLED</c> or
    /// <c>ACCESS_TOKEN_SCOPE_INSUFFICIENT</c>, or null when it named none.
    /// </summary>
    public string? GmailReason { get; init; }

    /// <summary>True when the account has no login that works, no token or one Google refused: it needs a login again.</summary>
    public bool LoggedOut { get; init; }

    /// <summary>The page Gmail's error names to fix it, such as the one that enables the Gmail API in the user's project, or null.</summary>
    public Uri? FixPage { get; init; }
}
