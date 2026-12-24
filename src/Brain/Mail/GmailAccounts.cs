namespace Brain.Mail;

/// <summary>
/// How a Gmail account is named, in one place: the account <c>work</c> is read through the connector scheme
/// <c>gmail-work</c>, whose server is <c>brain-gmail-work</c>. The plugin gives its server the same name from its side.
/// </summary>
internal static class GmailAccounts
{
    /// <summary>What a reader is told to do about an account with no login that works, and about none registered.</summary>
    public const string Connect = "./install.sh opens the installer; its Gmail section connects an account";

    private const string SchemePrefix = "gmail-";
    private const string ServerPrefix = "brain-gmail-";

    /// <summary>The scheme of an account's refs, such as <c>gmail-work</c>.</summary>
    public static string Scheme(string account) => SchemePrefix + account;

    /// <summary>The MCP server that reads an account, such as <c>brain-gmail-work</c>.</summary>
    public static string Server(string account) => ServerPrefix + account;

    /// <summary>
    /// The brain-gmail account the connector <paramref name="scheme"/> reads; refused with the registered schemes when
    /// <paramref name="connectors"/> has none, and when its server is not a brain-gmail account's.
    /// </summary>
    public static string AccountOf(Connectors connectors, string scheme)
    {
        var connector = connectors.Of(scheme);
        if (connector is null)
        {
            throw new BrainException(Unknown(scheme, connectors));
        }

        return AccountOf(connector);
    }

    /// <summary>The brain-gmail account <paramref name="connector"/> reads; refused when its server is not a brain-gmail account's.</summary>
    public static string AccountOf(Connector connector)
    {
        if (!connector.Server.StartsWith(ServerPrefix, StringComparison.Ordinal))
        {
            throw new BrainException($"{connector.Scheme} is read through {connector.Server}, not a brain-gmail account; brain mail reads only Gmail");
        }

        return connector.Server[ServerPrefix.Length..];
    }

    /// <summary>The refusal for a scheme no connector has, naming the registered ones, or how to connect one.</summary>
    public static string Unknown(string scheme, Connectors connectors)
    {
        var schemes = connectors.All.Select(connector => connector.Scheme).ToList();
        if (schemes.Count == 0)
        {
            return $"no connector {scheme}: none is registered in {Connectors.FileName}; {Connect}";
        }

        return $"no connector {scheme} in {Connectors.FileName}; the registered ones are {string.Join(", ", schemes)}";
    }
}
