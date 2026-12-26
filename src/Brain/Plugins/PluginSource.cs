using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Brain.Plugins;

/// <summary>
/// One outside source brain reads through a plugin of its own, such as Gmail through brain-gmail. Its accounts are the
/// connectors of <c>connectors.tsv</c> whose server is the plugin's program and the account's name, such as
/// <c>brain-gmail-work</c>. A read runs the plugin and parses the JSON it prints. The plugin holds the token and reads
/// only; brain never sees the token. It fails closed: a plugin that is not built, cannot start, exits non-zero, gives no
/// answer within the timeout or prints anything else is a refusal that says which.
/// </summary>
/// <param name="Program">The plugin's program, such as <c>brain-gmail</c>.</param>
/// <param name="Command">The command that reads it, such as <c>brain mail</c>.</param>
/// <param name="Service">The source as the user knows it, such as <c>Gmail</c>.</param>
/// <param name="Unit">What one login of it is called, such as <c>account</c>.</param>
/// <param name="Connect">What a reader is told to do about a login that does not work, and about none registered.</param>
internal sealed record PluginSource(string Program, string Command, string Service, string Unit, string Connect)
{
    private const int LoggedOut = 3;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private string ServerPrefix => Program + "-";

    /// <summary>
    /// The account the connector <paramref name="scheme"/> reads; refused with the registered schemes when
    /// <paramref name="connectors"/> has none, and when its server is not this plugin's.
    /// </summary>
    public string AccountOf(Connectors connectors, string scheme)
    {
        ArgumentNullException.ThrowIfNull(connectors);
        var connector = connectors.Of(scheme);
        if (connector is null)
        {
            throw new BrainException(Unknown(scheme, connectors));
        }

        return AccountOf(connector);
    }

    /// <summary>The account <paramref name="connector"/> reads; refused when its server is not this plugin's.</summary>
    public string AccountOf(Connector connector)
    {
        ArgumentNullException.ThrowIfNull(connector);
        if (!connector.Server.StartsWith(ServerPrefix, StringComparison.Ordinal))
        {
            throw new BrainException($"{connector.Scheme} is read through {connector.Server}, not a {Program} {Unit}; {Command} reads only {Service}");
        }

        return connector.Server[ServerPrefix.Length..];
    }

    /// <summary>The document <paramref name="reference"/> names, refused when its scheme is no connector or its id is malformed.</summary>
    public ConnectorRef Document(Connectors connectors, string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (Ref.Parse(reference, connectors) is not ConnectorRef document)
        {
            var scheme = reference.Split(Ref.Separator)[0];
            throw new BrainException(Unknown(scheme, connectors));
        }

        BrainException.ThrowIf(document.Problem());
        return document;
    }

    /// <summary>
    /// Runs <paramref name="command"/> of <paramref name="account"/> with the program at <paramref name="path"/>, null when
    /// it is not built, and reads the JSON it prints, which is <paramref name="what"/>, with <paramref name="read"/>.
    /// </summary>
    // navarone: 0000315
    public T Read<T>(string? path, string command, string account, IReadOnlyList<string> rest, string what, Func<JsonElement, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (path is null)
        {
            throw new BrainException($"{Program} is not built beside brain; ./install.sh builds it");
        }

        var json = Run(path, command, account, rest);
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement);
        }
        catch (Exception unreadable) when (unreadable is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new BrainException($"{Program} printed something that is not {what}: {unreadable.Message}");
        }
    }

    /// <summary>The string <paramref name="name"/> of <paramref name="element"/>; throws when it is missing or not a string.</summary>
    public static string Text(JsonElement element, string name) =>
        element.GetProperty(name).GetString() ?? throw new InvalidOperationException($"{name} is null");

    /// <summary>The refusal for a scheme no connector has, naming the registered ones, or how to connect one.</summary>
    private string Unknown(string scheme, Connectors connectors)
    {
        var schemes = connectors.All.Select(connector => connector.Scheme).ToList();
        if (schemes.Count == 0)
        {
            return $"no connector {scheme}: none is registered in {Connectors.FileName}; {Connect}";
        }

        return $"no connector {scheme} in {Connectors.FileName}; the registered ones are {string.Join(", ", schemes)}";
    }

    /// <summary>What the plugin prints for <paramref name="command"/> of <paramref name="account"/>, or the refusal it gave.</summary>
    private string Run(string path, string command, string account, IReadOnlyList<string> rest)
    {
        using var process = Start(path, [command, account, .. rest]);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new BrainException($"{Program} gave no answer within {Timeout.TotalSeconds} seconds");
        }

        if (process.ExitCode == LoggedOut)
        {
            throw new BrainException($"the {Service} {Unit} {account} has no login that works; {Connect}");
        }

        if (process.ExitCode != 0)
        {
            throw new BrainException($"{Program} exited {process.ExitCode}: {errors.GetAwaiter().GetResult().Trim()}");
        }

        return output.GetAwaiter().GetResult();
    }

    private static Process Start(string path, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(path)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            return Process.Start(start) ?? throw new BrainException($"{path} did not start");
        }
        catch (Win32Exception error)
        {
            throw new BrainException($"{path} did not start: {error.Message}");
        }
    }
}
