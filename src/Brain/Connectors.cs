namespace Brain;

/// <summary>One line of <c>connectors.tsv</c>: a scheme edges write as <c>scheme:id</c>, and the MCP server that reads it.</summary>
internal sealed record Connector(string Scheme, string Server);

/// <summary>
/// The connectors from <c>connectors.tsv</c> in the data repo, a tsv of scheme and server, one line each, as
/// projects.tsv maps a project name to its path. A connector is an outside source, one account of it per scheme, read
/// through our own MCP server, which the agent's MCP client registers under the name the line gives; an edge names one
/// of its documents as <c>scheme:id</c>, never by an endpoint or a path.
/// </summary>
internal sealed class Connectors
{
    public const string FileName = "connectors.tsv";
    public const string Header = "scheme\tserver";
    private const char Tab = '\t';
    private const int Columns = 2;

    public static readonly Connectors None = new([]);

    private readonly Dictionary<string, Connector> bySchemes;

    private Connectors(IEnumerable<Connector> connectors)
    {
        bySchemes = new Dictionary<string, Connector>(StringComparer.Ordinal);
        foreach (var connector in connectors)
        {
            bySchemes.TryAdd(connector.Scheme, connector);
        }
    }

    public IEnumerable<Connector> All => bySchemes.Values;

    /// <summary>The connector registered under <paramref name="scheme"/>, null when none is.</summary>
    public Connector? Of(string scheme) => bySchemes.GetValueOrDefault(scheme);

    public static Connectors Load(string home)
    {
        var path = Path.Combine(home, FileName);
        if (!File.Exists(path))
        {
            return None;
        }

        return new Connectors(File.ReadLines(path).Skip(1).Select(Parse).OfType<Connector>());
    }

    /// <summary>
    /// Registers <paramref name="connector"/> and says whether it is new. It refuses:
    /// a scheme that is not lowercase-hyphenated;
    /// a scheme that is a scope, a ref kind or a project in projects.tsv, since its refs would read as something else;
    /// a scheme registered for another server;
    /// a server name that is empty or holds a tab or a line break.
    /// </summary>
    public static bool Add(string home, Connector connector)
    {
        BrainException.ThrowIf(Problem(home, connector));
        var taken = Load(home).Of(connector.Scheme);
        if (taken == connector)
        {
            return false;
        }

        if (taken is not null)
        {
            throw new BrainException($"the scheme {connector.Scheme} is registered for {taken.Server}");
        }

        var path = Path.Combine(home, FileName);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, Header + NodeSyntax.NewLine);
        }

        File.AppendAllText(path, connector.Scheme + Tab + connector.Server + NodeSyntax.NewLine);
        return true;
    }

    /// <summary>
    /// Removes the connector registered under <paramref name="scheme"/> and returns it; a scheme registered for none is
    /// refused. Edges that rest on its documents stay as they are.
    /// </summary>
    public static Connector Remove(string home, string scheme)
    {
        var removed = Load(home).Of(scheme) ?? throw new BrainException($"no connector {scheme} in {FileName}");
        var path = Path.Combine(home, FileName);
        var kept = new List<string>();
        foreach (var line in File.ReadLines(path))
        {
            if (Parse(line) == removed)
            {
                continue;
            }

            kept.Add(line + NodeSyntax.NewLine);
        }

        File.WriteAllText(path, string.Concat(kept));
        return removed;
    }

    private static string? Problem(string home, Connector connector)
    {
        var scheme = connector.Scheme;
        if (!Slugs.IsValid(scheme))
        {
            return $"scheme {scheme} is not lowercase-hyphenated";
        }

        if (ScopeNames.IsScope(scheme) || TypedRefKinds.IsKind(scheme))
        {
            return $"scheme {scheme} is a scope or a ref kind, so {scheme}:id would not name a connector's document";
        }

        if (ProjectRegistry.Named(home, scheme) is not null)
        {
            return $"scheme {scheme} is a project in {ProjectRegistry.FileName}, so {scheme}:id would name its node";
        }

        if (string.IsNullOrWhiteSpace(connector.Server))
        {
            return "a connector needs the name of the MCP server that serves it";
        }

        if (connector.Server.IndexOfAny([Tab, '\n', '\r']) >= 0)
        {
            return "a server name holds no tab or line break";
        }

        return null;
    }

    private static Connector? Parse(string line)
    {
        var cells = line.Split(Tab);
        if (cells.Length != Columns)
        {
            return null;
        }

        return new Connector(cells[0], cells[1]);
    }
}
