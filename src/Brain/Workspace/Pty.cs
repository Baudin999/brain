using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Brain.Workspace;

/// <summary>
/// A pseudo-terminal from libc, on Linux and macOS, since .NET offers none: its master, which the server reads and writes, and a
/// program started on its other side as the leader of a session of its own, with that side as its controlling terminal
/// and as its stdin, stdout and stderr. The master closes on exec, so no other child of the server holds it. The program
/// starts with every signal at its default, as a terminal emulator starts its shell, since .NET ignores SIGPIPE. The
/// master is read and written through libc too: .NET reads and writes only a file it can seek in.
/// </summary>
// navarone: 0000279
internal static unsafe partial class Pty
{
    private const string Libc = "libc";
    private const int ReadWrite = 0x2;
    private const short SignalDefaults = 0x04;
    private const short SignalMask = 0x08;
    private const int Hangup = 1;
    private const int Kill = 9;
    private const int Interrupted = 4;

    /// <summary>
    /// Room for glibc's posix_spawnattr_t, 336 bytes on x86-64, its file actions, 80, and a sigset_t, 128. macOS needs
    /// less: a pointer for each of the first two, and 4 bytes.
    /// </summary>
    private const int Room = 1024;

    // The flags whose values the two systems' headers give apart.
    private static readonly int NoControllingTerminal = OperatingSystem.IsMacOS() ? 0x20000 : 0x100;
    private static readonly int CloseOnExec = OperatingSystem.IsMacOS() ? 0x1000000 : 0x80000;
    private static readonly nuint SetWindowSize = OperatingSystem.IsMacOS() ? 0x80087467 : 0x5414u;
    private static readonly short NewSession = OperatingSystem.IsMacOS() ? (short)0x400 : (short)0x80;

    /// <summary>
    /// ioctl takes its third argument as a variadic one. Everywhere but on an Apple silicon Mac that is passed as any
    /// other; there it goes on the stack, never in a register.
    /// </summary>
    private static readonly bool VariadicOnStack = OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    /// <summary>
    /// Starts <paramref name="argv"/>, found on PATH, in <paramref name="folder"/> with <paramref name="environment"/> on
    /// a new terminal of <paramref name="columns"/> by <paramref name="rows"/>: the master and the program's pid.
    /// </summary>
    public static (SafeFileHandle Master, int Pid) Start(IReadOnlyList<string> argv, string folder, IReadOnlyList<string> environment, int columns, int rows)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            throw new BrainException("a terminal needs Linux or macOS");
        }

        var master = new SafeFileHandle(Opened(OpenMaster(ReadWrite | NoControllingTerminal | CloseOnExec), "posix_openpt"), ownsHandle: true);
        try
        {
            Check(GrantPt(master), "grantpt");
            Check(UnlockPt(master), "unlockpt");
            // macOS gives the terminal a size only while its other side is open, so it stays open here until the program has it.
            var side = SideOf(master);
            using var held = new SafeFileHandle(Opened(Open(side, ReadWrite | NoControllingTerminal | CloseOnExec), "open " + side), ownsHandle: true);
            Resize(master, columns, rows);
            var pid = Spawn(argv, folder, environment, side);
            return (master, pid);
        }
        catch
        {
            master.Dispose();
            throw;
        }
    }

    /// <summary>Tells the terminal behind <paramref name="master"/> its size, which sends its program SIGWINCH.</summary>
    public static void Resize(SafeFileHandle master, int columns, int rows)
    {
        var size = new WindowSize((ushort)rows, (ushort)columns, 0, 0);
        if (VariadicOnStack)
        {
            Check(SetSizeOnStack(master, SetWindowSize, 0, 0, 0, 0, 0, 0, ref size), "ioctl TIOCSWINSZ");
            return;
        }

        Check(SetSize(master, SetWindowSize, ref size), "ioctl TIOCSWINSZ");
    }

    /// <summary>
    /// Reads what the program wrote into <paramref name="buffer"/>: how much, or 0 once the program's side closed, which
    /// Linux reads as EIO and macOS as the end.
    /// </summary>
    public static int Read(SafeFileHandle master, Span<byte> buffer)
    {
        while (true)
        {
            nint read;
            fixed (byte* at = buffer)
            {
                read = ReadFrom(master, at, (nuint)buffer.Length);
            }

            if (read >= 0)
            {
                return (int)read;
            }

            if (Marshal.GetLastPInvokeError() != Interrupted)
            {
                return 0;
            }
        }
    }

    /// <summary>Writes all of <paramref name="bytes"/> to the program, or what of them fit before its side closed.</summary>
    public static void Write(SafeFileHandle master, ReadOnlySpan<byte> bytes)
    {
        var left = bytes;
        while (left.Length > 0)
        {
            nint written;
            fixed (byte* at = left)
            {
                written = WriteTo(master, at, (nuint)left.Length);
            }

            if (written >= 0)
            {
                left = left[(int)written..];
                continue;
            }

            if (Marshal.GetLastPInvokeError() != Interrupted)
            {
                return;
            }
        }
    }

    /// <summary>Hangs up on <paramref name="pid"/>, as a terminal closing does; false when it is gone.</summary>
    public static bool HangUp(int pid) => Signal(pid, Hangup) == 0;

    /// <summary>Kills <paramref name="pid"/>; false when it is gone.</summary>
    public static bool End(int pid) => Signal(pid, Kill) == 0;

    /// <summary>
    /// Waits until <paramref name="pid"/>, a child of this process, ended, reaps it, and gives its exit code as a shell
    /// says it: its status, or 128 and the signal that killed it.
    /// </summary>
    public static int Wait(int pid)
    {
        if (WaitPid(pid, out var status, 0) != pid)
        {
            return -1;
        }

        var signal = status & 0x7f;
        if (signal != 0)
        {
            return 128 + signal;
        }

        return (status >> 8) & 0xff;
    }

    /// <summary>The path of the terminal's other side, as /dev/pts/3, or /dev/ttys003 on macOS.</summary>
    private static string SideOf(SafeFileHandle master)
    {
        var name = stackalloc byte[256];
        if (SideName(master, name, 256) != 0)
        {
            throw BrainException.Failed("ptsname_r failed: errno " + Marshal.GetLastPInvokeError());
        }

        return Marshal.PtrToStringUTF8((nint)name)!;
    }

    private static int Spawn(IReadOnlyList<string> argv, string folder, IReadOnlyList<string> environment, string side)
    {
        var attributes = (nint)NativeMemory.AllocZeroed(Room);
        var actions = (nint)NativeMemory.AllocZeroed(Room);
        var signals = (nint)NativeMemory.AllocZeroed(Room);
        var arguments = Strings(argv);
        var variables = Strings(environment);
        try
        {
            Spawned(AttrInit(attributes), "posix_spawnattr_init");
            Spawned(ActionsInit(actions), "posix_spawn_file_actions_init");
            _ = FillSet(signals);
            Spawned(SetDefaults(attributes, signals), "posix_spawnattr_setsigdefault");
            _ = EmptySet(signals);
            Spawned(SetMask(attributes, signals), "posix_spawnattr_setsigmask");
            Spawned(SetFlags(attributes, (short)(NewSession | SignalDefaults | SignalMask)), "posix_spawnattr_setflags");
            Spawned(AddChdir(actions, folder), "posix_spawn_file_actions_addchdir_np");
            Spawned(AddOpen(actions, 0, side, ReadWrite, 0), "posix_spawn_file_actions_addopen");
            Spawned(AddDup(actions, 0, 1), "posix_spawn_file_actions_adddup2");
            Spawned(AddDup(actions, 0, 2), "posix_spawn_file_actions_adddup2");
            Spawned(SpawnP(out var pid, argv[0], actions, attributes, arguments, variables), "posix_spawnp " + argv[0]);
            return pid;
        }
        finally
        {
            _ = ActionsDestroy(actions);
            _ = AttrDestroy(attributes);
            NativeMemory.Free((void*)attributes);
            NativeMemory.Free((void*)actions);
            NativeMemory.Free((void*)signals);
            Free(arguments);
            Free(variables);
        }
    }

    /// <summary>A null-ended array of UTF-8 strings, as exec takes its arguments and its environment.</summary>
    private static nint Strings(IReadOnlyList<string> values)
    {
        var array = (nint*)NativeMemory.AllocZeroed((nuint)(values.Count + 1), (nuint)sizeof(nint));
        for (var at = 0; at < values.Count; at++)
        {
            array[at] = Marshal.StringToCoTaskMemUTF8(values[at]);
        }

        return (nint)array;
    }

    private static void Free(nint strings)
    {
        var array = (nint*)strings;
        for (var at = 0; array[at] != 0; at++)
        {
            Marshal.FreeCoTaskMem(array[at]);
        }

        NativeMemory.Free(array);
    }

    private static nint Opened(int fd, string call)
    {
        if (fd < 0)
        {
            throw BrainException.Failed(call + " failed: errno " + Marshal.GetLastPInvokeError());
        }

        return fd;
    }

    private static void Check(int result, string call)
    {
        if (result != 0)
        {
            throw BrainException.Failed(call + " failed: errno " + Marshal.GetLastPInvokeError());
        }
    }

    /// <summary>posix_spawn and its helpers return the error itself, not -1 with errno.</summary>
    private static void Spawned(int error, string call)
    {
        if (error != 0)
        {
            throw BrainException.Failed(call + " failed: errno " + error);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct WindowSize(ushort Rows, ushort Columns, ushort Width, ushort Height);

    [LibraryImport(Libc, EntryPoint = "posix_openpt", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int OpenMaster(int flags);

    [LibraryImport(Libc, EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Open(string path, int flags);

    [LibraryImport(Libc, EntryPoint = "grantpt", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int GrantPt(SafeFileHandle master);

    [LibraryImport(Libc, EntryPoint = "unlockpt", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int UnlockPt(SafeFileHandle master);

    [LibraryImport(Libc, EntryPoint = "ptsname_r", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SideName(SafeFileHandle master, byte* name, nuint length);

    [LibraryImport(Libc, EntryPoint = "ioctl", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetSize(SafeFileHandle master, nuint request, ref WindowSize size);

    /// <summary>The same ioctl with the six registers left after its two named arguments filled, so <paramref name="size"/> goes on the stack.</summary>
    [LibraryImport(Libc, EntryPoint = "ioctl", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetSizeOnStack(SafeFileHandle master, nuint request, nint x2, nint x3, nint x4, nint x5, nint x6, nint x7, ref WindowSize size);

    [LibraryImport(Libc, EntryPoint = "read", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint ReadFrom(SafeFileHandle fd, byte* buffer, nuint count);

    [LibraryImport(Libc, EntryPoint = "write", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint WriteTo(SafeFileHandle fd, byte* buffer, nuint count);

    [LibraryImport(Libc, EntryPoint = "kill", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Signal(int pid, int signal);

    [LibraryImport(Libc, EntryPoint = "waitpid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int WaitPid(int pid, out int status, int options);

    [LibraryImport(Libc, EntryPoint = "sigfillset")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int FillSet(nint set);

    [LibraryImport(Libc, EntryPoint = "sigemptyset")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int EmptySet(nint set);

    [LibraryImport(Libc, EntryPoint = "posix_spawnattr_init")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AttrInit(nint attributes);

    [LibraryImport(Libc, EntryPoint = "posix_spawnattr_destroy")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AttrDestroy(nint attributes);

    [LibraryImport(Libc, EntryPoint = "posix_spawnattr_setflags")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetFlags(nint attributes, short flags);

    [LibraryImport(Libc, EntryPoint = "posix_spawnattr_setsigdefault")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetDefaults(nint attributes, nint set);

    [LibraryImport(Libc, EntryPoint = "posix_spawnattr_setsigmask")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetMask(nint attributes, nint set);

    [LibraryImport(Libc, EntryPoint = "posix_spawn_file_actions_init")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ActionsInit(nint actions);

    [LibraryImport(Libc, EntryPoint = "posix_spawn_file_actions_destroy")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ActionsDestroy(nint actions);

    [LibraryImport(Libc, EntryPoint = "posix_spawn_file_actions_addchdir_np", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AddChdir(nint actions, string folder);

    [LibraryImport(Libc, EntryPoint = "posix_spawn_file_actions_addopen", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AddOpen(nint actions, int fd, string path, int flags, uint mode);

    [LibraryImport(Libc, EntryPoint = "posix_spawn_file_actions_adddup2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AddDup(nint actions, int fd, int to);

    [LibraryImport(Libc, EntryPoint = "posix_spawnp", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SpawnP(out int pid, string file, nint actions, nint attributes, nint argv, nint envp);
}
