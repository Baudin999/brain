using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Brain.PluginKit;

/// <summary>
/// The MCP server of one account of a source: a name, what it tells its client, and two read-only tools, <c>search</c> and
/// <c>fetch</c>. A <see cref="PluginException"/> a tool throws becomes a tool error whose message the agent sees.
/// </summary>
/// <param name="Name">The name an MCP client registers the server under, and the server gives itself.</param>
/// <param name="Instructions">What the server tells its client it reads.</param>
/// <param name="Search">The method behind <c>search</c>; its attributes describe the tool.</param>
/// <param name="Fetch">The method behind <c>fetch</c>; its attributes describe the tool.</param>
internal sealed record PluginServer(string Name, string Instructions, Delegate Search, Delegate Fetch)
{
    private const string Version = "1.0.0";

    /// <summary>Runs <paramref name="serve"/> over stdio, as an MCP client starts the server <paramref name="name"/>.</summary>
    public static async Task OverStdio(string name, Func<ITransport, Task> serve)
    {
        ArgumentNullException.ThrowIfNull(serve);
        var transport = new StdioServerTransport(name);
        await using (transport.ConfigureAwait(false))
        {
            await serve(transport).ConfigureAwait(false);
        }
    }

    /// <summary>Serves over <paramref name="transport"/> until the client goes away.</summary>
    public async Task Run(ITransport transport, CancellationToken cancel)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = Name, Version = Version },
            ServerInstructions = Instructions,
            ToolCollection = [new Tool(Search, "search"), new Tool(Fetch, "fetch")],
        };
        var server = McpServer.Create(transport, options);
        await using (server.ConfigureAwait(false))
        {
            await server.RunAsync(cancel).ConfigureAwait(false);
        }
    }

    /// <summary>A read-only tool named <paramref name="name"/> that runs <paramref name="read"/>.</summary>
    private sealed class Tool(Delegate read, string name) : DelegatingMcpServerTool(Create(read, ReadOnly(name)))
    {
        public override async ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken = default)
        {
            try
            {
                return await base.InvokeAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (PluginException failed)
            {
                throw new McpException(failed.Message, failed);
            }
        }

        private static McpServerToolCreateOptions ReadOnly(string name) =>
            new() { Name = name, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true };
    }
}
