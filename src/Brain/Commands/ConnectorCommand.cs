namespace Brain.Commands;

/// <summary>
/// <c>brain connector add</c> and <c>brain connector remove</c>: the one door to the data repo's <c>connectors.tsv</c>.
/// It registers a scheme with the MCP server that serves it, so an edge can rest on one of that source's documents as
/// <c>scheme:id</c>, and removes a scheme again.
/// </summary>
internal static class ConnectorCommand
{
    public const string Name = "connector";
    private static readonly string Usage = Help.UsageOf(Name);
    private const string Add = "add";
    private const string Remove = "remove";
    private const string Registered = "registered";
    private const string AlreadyRegistered = "already registered";
    private const string Removed = "removed";
    private const int SchemeArgument = 1;
    private const int ServerArgument = 2;

    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        var positional = Options.Parse(arguments).Positional;
        if (positional is [Remove, _])
        {
            return RunRemove(env, positional);
        }

        if (positional is not [Add, _, _])
        {
            throw BrainException.Usage(Usage);
        }

        var connector = new Connector(positional[SchemeArgument], positional[ServerArgument]);
        var added = Connectors.Add(env.Home, connector);
        var state = added ? Registered : AlreadyRegistered;
        env.Out.WriteLine($"{state} {connector.Scheme} {connector.Server}");
        return ExitCodes.Ok;
    }

    private static int RunRemove(BrainEnv env, IReadOnlyList<string> positional)
    {
        var connector = Connectors.Remove(env.Home, positional[SchemeArgument]);
        env.Out.WriteLine($"{Removed} {connector.Scheme} {connector.Server}");
        return ExitCodes.Ok;
    }
}
