using System.ComponentModel;
using System.Globalization;
using System.Diagnostics;
using Brain.Commands;

namespace Brain.Serving;

/// <summary>
/// Starts <c>brain serve</c>, or a workspace's server, as a process of its own, in the background, brain serve's output in
/// the data repo's <c>cache/serve.log</c>. It runs the published binary at its path beside this one, <c>cache/publish/brain</c>, so a
/// brain serve that restarts itself after a build starts the new build and never the image it runs from.
/// </summary>
internal static class ServeProcess
{
    private const string LogFile = "serve.log";
    private const string Binary = "brain";

    /// <summary>The log brain serve writes in the data repo.</summary>
    public static string Log(string home) => Path.Combine(home, Layout.CacheDir, LogFile);

    /// <summary>Starts brain serve where <see cref="Where"/> says, opening the window of <paramref name="window"/>.</summary>
    public static void Start(BrainEnv env, WindowApp window)
    {
        var (cwd, arguments) = Where(env);
        Start(Log(env.Home), cwd, [.. arguments, .. window.ServeFlags], "brain serve");
    }

    /// <summary>
    /// Starts the brain beside this one with <paramref name="arguments"/> in <paramref name="cwd"/>, in the background,
    /// its output appended to <paramref name="log"/>; <paramref name="what"/> names it when it will not start.
    /// </summary>
    public static void Start(string log, string cwd, IReadOnlyList<string> arguments, string what) =>
        Detached(log, cwd, Path.Combine(AppContext.BaseDirectory, Binary), arguments, what);

    /// <summary>
    /// Starts <paramref name="program"/> with <paramref name="arguments"/> in <paramref name="cwd"/>, in the background,
    /// its output appended to <paramref name="log"/>; <paramref name="what"/> names it when it will not start.
    /// </summary>
    public static void Detached(string log, string cwd, string program, IReadOnlyList<string> arguments, string what)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = cwd };
        foreach (var argument in new[] { "-c", "log=$1; shift; exec \"$@\" </dev/null >>\"$log\" 2>&1", "sh", log, program })
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using (Process.Start(start))
            {
            }
        }
        catch (Win32Exception error)
        {
            throw new BrainException($"{what} would not start in {cwd}: {error.Message}");
        }
    }

    /// <summary>
    /// The directory brain serve starts in and its arguments: the caller's directory and project. A directory or project
    /// removed since falls back to the data repo and to no project, so the new process can always start.
    /// </summary>
    internal static (string Cwd, IReadOnlyList<string> Arguments) Where(BrainEnv env) =>
        (Directory.Exists(env.Cwd) ? env.Cwd : env.Home,
         env.ProjectRepo is { } repo && Directory.Exists(repo) ? [ProjectFlag.Flag, repo, ServeCommand.Name] : [ServeCommand.Name]);
}
