namespace Brain.Commands;

/// <summary>Lists the connectors of <c>connectors.tsv</c>: each scheme and the MCP server that reads its documents.</summary>
internal static class ConnectorsCommand
{
    public const string Name = "connectors";
    private static readonly string Usage = Help.UsageOf(Name);
    private const string Gap = "  ";
    private const string None = "no connectors in " + Connectors.FileName;

    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        Options.Parse(arguments).Expect(0, Usage);
        var connectors = Connectors.Load(env.Home).All.ToList();
        if (connectors.Count == 0)
        {
            env.Out.WriteLine(None);
            return ExitCodes.Ok;
        }

        foreach (var connector in connectors)
        {
            env.Out.WriteLine(connector.Scheme + Gap + connector.Server);
        }

        return ExitCodes.Ok;
    }
}
