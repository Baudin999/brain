using Brain.Serving;

namespace Brain.Commands;

/// <summary>
/// <c>brain maintenance</c>: opens brain maintenance's window, the application beside brain ui for what is not daily
/// work, and starts <c>brain serve</c> in the background first when it is not running. There is one maintenance window:
/// the new one closes the maintenance window open before it, and no window of brain ui or brain code.
/// </summary>
internal static class MaintenanceCommand
{
    public const string Name = "maintenance";
    private static readonly string Usage = Help.UsageOf(Name);

    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        Options.ThrowIfAny(arguments, Usage);
        return UiCommand.Open(env, WindowApp.Maintenance, ServeCommand.Port());
    }
}
