using System.ComponentModel;
using System.Diagnostics;

namespace BrainInstaller;

/// <summary>
/// What the installer does to the machine outside its own code: run a program and hear each line it says, and open a
/// page in the user's own browser, where he is signed in to Google. A test puts a stand-in in its place.
/// </summary>
internal interface IMachine
{
    /// <summary>
    /// Runs <paramref name="program"/> with <paramref name="args"/> in <paramref name="directory"/>, with
    /// <paramref name="variables"/> set over the installer's own environment, and hands each line it writes, out or
    /// error, to <paramref name="line"/>. Returns its exit code, or 127 when it would not start.
    /// </summary>
    Task<int> Run(string program, IReadOnlyList<string> args, string directory, IReadOnlyDictionary<string, string> variables, Action<string> line, CancellationToken cancel);

    /// <summary>Opens <paramref name="page"/> in the user's browser.</summary>
    void Open(Uri page);
}

/// <summary>
/// The machine as it is: programs run as child processes, and a page opens with <c>xdg-open</c>, or <c>open</c> on
/// macOS. <c>BRAIN_OPEN</c> names another opener, as the drill's stand-in.
/// </summary>
internal sealed class ProcessMachine : IMachine
{
    public const string OpenVariable = "BRAIN_OPEN";
    private const int NotStarted = 127;

    public async Task<int> Run(string program, IReadOnlyList<string> args, string directory, IReadOnlyDictionary<string, string> variables, Action<string> line, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(line);
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        foreach (var (name, value) in variables)
        {
            start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, said) => Heard(said.Data, line);
        process.ErrorDataReceived += (_, said) => Heard(said.Data, line);
        try
        {
            process.Start();
        }
        catch (Win32Exception refused)
        {
            line($"{program} did not start: {refused.Message}");
            return NotStarted;
        }

        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return process.ExitCode;
    }

    public void Open(Uri page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var opener = Environment.GetEnvironmentVariable(OpenVariable);
        if (string.IsNullOrEmpty(opener))
        {
            opener = OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        }

        var start = new ProcessStartInfo(opener) { UseShellExecute = false };
        start.ArgumentList.Add(page.AbsoluteUri);
        try
        {
            using var process = Process.Start(start);
        }
        catch (Win32Exception refused)
        {
            throw new InstallerException($"{opener} would not open {page.AbsoluteUri}: {refused.Message}; open it yourself", refused);
        }
    }

    private static void Heard(string? said, Action<string> line)
    {
        if (said is null)
        {
            return;
        }

        line(said);
    }
}
