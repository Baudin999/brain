using System.Text.Json.Nodes;
using Brain;
using Brain.Code;

namespace BrainInstaller;

/// <summary>
/// Registers a working Gmail connection where it is used: with Claude Code, as the MCP server
/// <c>brain-gmail-&lt;name&gt;</c> of user scope, started as <c>&lt;server&gt; serve &lt;name&gt;</c>, and with brain, as
/// the connector <c>gmail-&lt;name&gt;</c> through <c>brain connector add</c>. Each is skipped when it is registered the
/// same already; a server registered with another command is removed and added again. Whether a connection is
/// registered is read from Claude Code's <c>.claude.json</c> and brain's <c>connectors.tsv</c>, never remembered, and a
/// removed connection is unregistered from both.
/// </summary>
internal sealed class Registrations(string checkout, string claudeHome, string userHome, IMachine machine)
{
    private const string Claude = "claude";

    /// <summary>The built server of the gmail plugin.</summary>
    public string Server => Path.Combine(checkout, CheckoutLayout.Plugins, "gmail", "brain-gmail");

    /// <summary>The brain CLI of the checkout, which runs the build in cache/publish.</summary>
    private string Cli => Path.Combine(checkout, "bin", "brain");

    /// <summary>True once brain and the server are built and the data repo is there, so a connection can be registered.</summary>
    public bool Ready(string brainHome) =>
        File.Exists(Server) && File.Exists(Path.Combine(checkout, CheckoutLayout.Publish, "brain")) && Directory.Exists(brainHome);

    /// <summary>
    /// True when the connection <paramref name="name"/> is registered as <see cref="Register"/> would register it: with
    /// Claude Code, starting this checkout's server, and with the brain at <paramref name="brainHome"/>.
    /// </summary>
    public bool IsRegistered(string name, string brainHome)
    {
        var server = GmailConnections.ServerOf(name);
        var scheme = GmailConnections.SchemeOf(name);
        if (!Same(name, Registered(server)))
        {
            return false;
        }

        return Connectors.Load(brainHome).Of(scheme) == new Connector(scheme, server);
    }

    /// <summary>
    /// Unregisters the connection <paramref name="name"/> from the brain at <paramref name="brainHome"/> and from Claude
    /// Code, each only where it is registered, saying each step to <paramref name="said"/>.
    /// </summary>
    public async Task<bool> Unregister(string name, string brainHome, Action<string> said, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(said);
        var server = GmailConnections.ServerOf(name);
        var scheme = GmailConnections.SchemeOf(name);
        if (Connectors.Load(brainHome).Of(scheme) is not null)
        {
            var variables = new Dictionary<string, string> { ["BRAIN_HOME"] = brainHome };
            var code = await machine.Run(Cli, ["connector", "remove", scheme], checkout, variables, said, cancel).ConfigureAwait(false);
            if (code != 0)
            {
                return false;
            }
        }

        if (Registered(server) is null)
        {
            return true;
        }

        var none = new Dictionary<string, string>();
        var removed = await machine.Run(Claude, ["mcp", "remove", "--scope", "user", server], checkout, none, said, cancel).ConfigureAwait(false);
        return removed == 0;
    }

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
        var code = await machine.Run(Cli, ["connector", "add", scheme, server], checkout, variables, said, cancel).ConfigureAwait(false);
        return code == 0;
    }

    private async Task<bool> Mcp(string name, string server, Action<string> said, CancellationToken cancel)
    {
        var registered = Registered(server);
        if (Same(name, registered))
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

    /// <summary>True when Claude Code starts the server of <paramref name="name"/> as <paramref name="registered"/> says, this checkout's server serving it.</summary>
    private bool Same(string name, (string Command, IReadOnlyList<string> Args)? registered)
    {
        if (registered is not { } found || found.Command != Server)
        {
            return false;
        }

        return found.Args.SequenceEqual(["serve", name], StringComparer.Ordinal);
    }

    /// <summary>
    /// The command and arguments Claude Code starts the user-scope MCP server <paramref name="server"/> with, from its
    /// <c>.claude.json</c>: in CLAUDE_CONFIG_DIR when that is set, else in the home folder. Null when it has none.
    /// </summary>
    // navarone: 0000246
    private (string Command, IReadOnlyList<string> Args)? Registered(string server)
    {
        var path = ClaudeFiles.StateFile(userHome, claudeHome);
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
