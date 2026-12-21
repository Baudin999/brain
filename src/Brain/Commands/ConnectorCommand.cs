namespace Brain.Commands;

/// <summary>
/// <c>brain connector add</c>: the one door to the data repo's <c>connectors.tsv</c>. It registers a scheme with the MCP
/// server that serves it, so an edge can rest on one of that source's documents as <c>scheme:id</c>.
/// </summary>
internal static class ConnectorCommand
{
    public const string Name = "connector";
    private static readonly string Usage = Help.UsageOf(Name);
    private const string Add = "add";
    private const string Registered = "registered ";
    private const string AlreadyRegistered = "already registered ";
    private const string Space = " ";
    private const int SchemeArgument = 1;
    private const int ServerArgument = 2;
    private const int ArgumentCount = 3;

    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        var positional = Options.Parse(arguments).Expect(ArgumentCount, Usage);
        if (positional[0] != Add)
        {
            throw BrainException.Usage(Usage);
        }

        var connector = new Connector(positional[SchemeArgument], positional[ServerArgument]);
        var added = Connectors.Add(env.Home, connector);
        env.Out.WriteLine((added ? Registered : AlreadyRegistered) + connector.Scheme + Space + connector.Server);
        return ExitCodes.Ok;
    }
}
