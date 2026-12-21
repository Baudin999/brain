using System.Text.RegularExpressions;

namespace Brain;

/// <summary>
/// A ref to a document of a connector: its registered scheme and the source's stable id, as <c>gmail-work:&lt;thread-id&gt;</c>.
/// It holds no endpoint and no path; the connector's MCP server reads the document.
/// </summary>
internal sealed partial record ConnectorRef(string Text, Connector Connector, string Id) : IRef
{
    private const string ViaPrefix = "via ";

    public NodeRef? Node => null;

    /// <summary>What a reader is told to follow the edge with: the MCP server that serves the scheme.</summary>
    public string Via => ViaPrefix + Connector.Server;

    public string? Problem()
    {
        if (IdShape().IsMatch(Id))
        {
            return null;
        }

        return $"malformed {Connector.Scheme} ref {Text}; its id is the source's stable id, with no whitespace";
    }

    [GeneratedRegex(@"^\S+$")]
    private static partial Regex IdShape();
}
