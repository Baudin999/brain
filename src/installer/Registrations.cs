using System.Text.Json.Nodes;
using Brain;

namespace BrainInstaller;

/// <summary>
/// Registers a working Gmail connection where it is used: with Claude Code, as the MCP server
/// <c>brain-gmail-&lt;name&gt;</c> of user scope, started as <c>&lt;server&gt; serve &lt;name&gt;</c>, and with brain, as
/// the connector <c>gmail-&lt;name&gt;</c> through <c>brain connector add</c>. Each is skipped when it is registered the
/// same already; a server registered with another command is removed and added again.
/// </summary>
internal sealed class Registrations(string checkout, string claudeHome, string userHome, IMachine machine)
{
    private const string Claude = "claude";

    /// <summary>The built server of the gmail plugin.</summary>
    public string Server => Path.Combine(checkout, global::Brain.CheckoutLayout.Plugins, "gmail", "brain-gmail");

    /// <summary>The brain CLI of the checkout, which runs the build in cache/publish.</summary>
    private string Brain => Path.Combine(checkout, "bin", "brain");

    /// <summary>True once brain and the server are built and the data repo is there, so a connection can be registered.</summary>
    public bool Ready(string brainHome) =>
        File.Exists(Server) && File.Exists(Path.Combine(checkout, global::Brain.CheckoutLayout.Publish, "brain")) && Directory.Exists(brainHome);

    /// <summary>Registers the connection <paramref name="name"/> with Claude Code and with the brain at <paramref name="brainHome"/>, saying each step to <paramref name="said"/>.</summary>
    public async Task<bool> Register(string name, string brainHome, Action<string> said, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(said);
        var server = GmailConnections.ServerOf(name);
        var scheme = GmailConnections.SchemeOf(name);
        if (!await Mcp(name, server, said, cancel).ConfigureAwait(false))
        {
            return false;
        }

        if (Connectors.Load(brainHome).Of(scheme) == new Connector(scheme, server))
        {
            said($"skipped    brain connector {scheme} (registered for {server} already)");
            return true;
        }

        var variables = new Dictionary<string, string> { ["BRAIN_HOME"] = brainHome };
        var code = await machine.Run(Brain, ["connector", "add", scheme, server], checkout, variables, said, cancel).ConfigureAwait(false);
        return code == 0;
    }

    private async Task<bool> Mcp(string name, string server, Action<string> said, CancellationToken cancel)
    {
        string[] wanted = ["serve", name];
        var registered = Registered(server);
        if (registered is { } same && same.Command == Server && same.Args.SequenceEqual(wanted, StringComparer.Ordinal))
        {
            said($"skipped    claude mcp {server} (registered the same already)");
            return true;
        }

        var none = new Dictionary<string, string>();
        if (registered is not null)
        {
            said($"replacing  claude mcp {server}: it starts {registered.Value.Command} now");
            var removed = await machine.Run(Claude, ["mcp", "remove", "--scope", "user", server], checkout, none, said, cancel).ConfigureAwait(false);
            if (removed != 0)
            {
                return false;
            }
        }

        var added = await machine.Run(Claude, ["mcp", "add", "--scope", "user", server, "--", Server, "serve", name], checkout, none, said, cancel).ConfigureAwait(false);
        return added == 0;
    }

    /// <summary>
    /// The command and arguments Claude Code starts the user-scope MCP server <paramref name="server"/> with, from its
    /// <c>.claude.json</c>: in CLAUDE_CONFIG_DIR when that is set, else in the home folder. Null when it has none.
    /// </summary>
    // navarone: 0000246
    private (string Command, IReadOnlyList<string> Args)? Registered(string server)
    {
        var path = Path.Combine(userHome, ".claude.json");
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")))
        {
            path = Path.Combine(claudeHome, ".claude.json");
        }

        if (!File.Exists(path))
        {
            return null;
        }

        JsonNode? entry;
        try
        {
            entry = JsonNode.Parse(File.ReadAllText(path))?["mcpServers"]?[server];
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        var command = entry?["command"]?.GetValue<string>();
        if (command is null)
        {
            return null;
        }

        var args = new List<string>();
        foreach (var arg in entry!["args"]?.AsArray() ?? [])
        {
            args.Add(arg?.GetValue<string>() ?? string.Empty);
        }

        return (command, args);
    }
}
