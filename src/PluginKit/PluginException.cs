namespace Brain.PluginKit;

/// <summary>A failure of a plugin the user or the agent can act on. Its message is told as it is, never as a stack trace.</summary>
public sealed class PluginException : Exception
{
    /// <summary>The exit of a read whose account has no login that works, so brain can say how to log it in.</summary>
    public const int LoggedOutExit = 3;

    private const int FailureExit = 1;

    public PluginException()
    {
    }

    public PluginException(string message)
        : base(message)
    {
    }

    public PluginException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>The code the source gave its refusal, such as Google's <c>invalid_grant</c> or Slack's <c>channel_not_found</c>, or null when it named none.</summary>
    public string? SourceError { get; init; }

    /// <summary>True when the account has no login that works, no token or one the source refused: it needs a login again.</summary>
    public bool LoggedOut { get; init; }

    /// <summary>The page the source names to fix it, such as the one that enables the Gmail API in the user's project, or null.</summary>
    public Uri? FixPage { get; init; }

    /// <summary>What a plugin's process exits with for this failure.</summary>
    public int Exit
    {
        get
        {
            if (LoggedOut)
            {
                return LoggedOutExit;
            }

            return FailureExit;
        }
    }
}
