namespace BrainInstaller;

/// <summary>
/// The installer's command line: where the choices are kept, whether it publishes on them, and the flags that preset
/// one choice each. A preset takes the place of the stored choice, and the install stores it.
/// </summary>
internal sealed record InstallerOptions(string? Settings, bool Publish, InstallChoices Presets)
{
    public const string Usage = """
        usage: brain-installer [--settings <path>] [--publish] [presets]

          --settings <path>          keep the choices in this file, not in ~/.config/brain/install.json
          --publish                  build, install and register on the stored choices, asking nothing they answer

        presets, each one choice:
          --user | --development     install as a user, or for brain's own development
          --harness-parts <list>     development: the parts linked to this checkout, comma-separated, or none
          --permission-mode <mode>   the mode Claude Code starts in
          --data <dir>               where your personal files, the data repo, go
          --replace-claude-md | --keep-claude-md
          --replace-settings | --keep-settings
          --aot | --jit              build brain and its plugins with Native AOT, or JIT
          --gmail <list>             the Gmail connections, comma-separated, each name[:address[:project id]]
        """;

    /// <summary>
    /// The options <paramref name="args"/> give, each preset made as the window's choose makes it; a flag the installer
    /// does not know is refused with the usage.
    /// </summary>
    // navarone: 0000245
    public static InstallerOptions Parse(IReadOnlyList<string> args, string userHome)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? settings = null;
        var publish = false;
        var presets = new InstallChoices();
        for (var at = 0; at < args.Count; at++)
        {
            var flag = args[at];
            switch (flag)
            {
                case "--settings":
                    settings = Path.GetFullPath(Value(args, ref at));
                    break;
                case "--publish":
                    publish = true;
                    break;
                case "--user":
                    presets = presets with { Development = false };
                    break;
                case "--development":
                    presets = presets with { Development = true };
                    break;
                case "--harness-parts":
                    presets = Choice.Make(presets, Choice.Parts, Value(args, ref at), userHome);
                    break;
                case "--permission-mode":
                    presets = Choice.Make(presets, Choice.Mode, Value(args, ref at), userHome);
                    break;
                case "--data":
                    presets = Choice.Make(presets, Choice.Data, Value(args, ref at), userHome);
                    break;
                case "--replace-claude-md":
                    presets = presets with { KeepClaudeMd = false };
                    break;
                case "--keep-claude-md":
                    presets = presets with { KeepClaudeMd = true };
                    break;
                case "--replace-settings":
                    presets = presets with { KeepSettings = false };
                    break;
                case "--keep-settings":
                    presets = presets with { KeepSettings = true };
                    break;
                case "--aot":
                    presets = presets with { Aot = true };
                    break;
                case "--jit":
                    presets = presets with { Aot = false };
                    break;
                case "--gmail":
                    presets = Choice.Make(presets, Choice.Gmail, Value(args, ref at), userHome);
                    break;
                default:
                    throw new InstallerException($"brain-installer does not know {flag}\n{Usage}");
            }
        }

        return new InstallerOptions(settings, publish, presets);
    }

    private static string Value(IReadOnlyList<string> args, ref int at)
    {
        var flag = args[at];
        at++;
        if (at >= args.Count)
        {
            throw new InstallerException($"{flag} needs a value\n{Usage}");
        }

        return args[at];
    }
}
