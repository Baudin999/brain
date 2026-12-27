using System.Diagnostics;
using System.Globalization;
using Brain.Workspace;

namespace Brain.Tests;

/// <summary>The pseudo-terminal itself, on Linux and macOS alike.</summary>
public sealed class PtyTests
{
    /// <summary>A program the server starts beside a terminal does not hold the terminal's master.</summary>
    [Fact]
    public void NoOtherChildHoldsTheMaster()
    {
        var (master, pid) = Pty.Start(["cat"], Path.GetTempPath(), ["PATH=/usr/bin:/bin"], 80, 24);
        using (master)
        {
            var fd = master.DangerousGetHandle().ToString(CultureInfo.InvariantCulture);
            using var other = Process.Start("bash", ["-c", "test ! -e /dev/fd/" + fd]);
            other.WaitForExit();
            Pty.End(pid);
            Pty.Wait(pid);

            Assert.Equal(0, other.ExitCode);
        }
    }

    /// <summary>The terminal is the program's controlling one, so /dev/tty opens and Ctrl+C reaches the program.</summary>
    [Fact]
    public void TheProgramHasTheTerminalAsItsControllingOne()
    {
        var (master, pid) = Pty.Start(["bash", "-c", "echo ready >/dev/tty; exec sleep 30"], Path.GetTempPath(), ["PATH=/usr/bin:/bin"], 80, 24);
        using (master)
        {
            var buffer = new byte[256];
            var read = Pty.Read(master, buffer);
            Pty.Write(master, [0x03]);

            Assert.True(read > 0);
            Assert.StartsWith("ready", System.Text.Encoding.UTF8.GetString(buffer, 0, read), StringComparison.Ordinal);
            // On macOS a program ends only once what it wrote is read.
            while (Pty.Read(master, buffer) > 0)
            {
            }

            Assert.Equal(128 + 2, Pty.Wait(pid));
        }
    }
}
