using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Brain.Serving;

/// <summary>
/// Which process of this account listens on a port: the brain serve that holds brain's port, for the command that stops
/// it.
/// </summary>
internal static class PortHolder
{
    private const string Sockets = "/proc/net/tcp";
    private const string Listening = "0A";

    /// <summary>
    /// The process of this account that listens on <paramref name="port"/> over IPv4, or null when none does or this
    /// account cannot see it. On Linux and WSL it reads <c>/proc</c>; elsewhere, as on macOS, it asks lsof.
    /// </summary>
    // navarone: 0000305
    public static int? Of(int port) => File.Exists(Sockets) ? FromProc(port) : FromLsof(port);

    /// <summary>Reads the socket's inode from <c>/proc/net/tcp</c> and finds the process that holds it among the account's own.</summary>
    // navarone: 0000302
    private static int? FromProc(int port)
    {
        var inode = ListeningInode(port);
        if (inode is null)
        {
            return null;
        }

        var socket = "socket:[" + inode + "]";
        foreach (var process in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(process), NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                continue;
            }

            try
            {
                if (Directory.EnumerateFileSystemEntries(Path.Combine(process, "fd")).Any(fd => new FileInfo(fd).LinkTarget == socket))
                {
                    return pid;
                }
            }
            catch (Exception error) when (error is UnauthorizedAccessException or IOException)
            {
                // Another account's process, or one that ended while we looked.
            }
        }

        return null;
    }

    /// <summary>The inode of the IPv4 socket listening on <paramref name="port"/> in <c>/proc/net/tcp</c>; null when none does.</summary>
    private static string? ListeningInode(int port)
    {
        var suffix = ":" + port.ToString("X4", CultureInfo.InvariantCulture);
        foreach (var line in File.ReadLines(Sockets).Skip(1))
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length <= 9)
            {
                continue;
            }

            if (!fields[1].EndsWith(suffix, StringComparison.Ordinal))
            {
                continue;
            }

            if (fields[3] != Listening)
            {
                continue;
            }

            return fields[9];
        }

        return null;
    }

    /// <summary>Asks <c>lsof</c> which process listens on the port; null when it names none or will not run.</summary>
    private static int? FromLsof(int port)
    {
        var start = new ProcessStartInfo("lsof") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-t", "-i", "tcp:" + port.ToString(CultureInfo.InvariantCulture), "-sTCP:LISTEN" })
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var lsof = Process.Start(start)!;
            var said = lsof.StandardOutput.ReadToEnd();
            lsof.WaitForExit();
            var first = said.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            return int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
