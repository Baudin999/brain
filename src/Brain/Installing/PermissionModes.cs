namespace Brain.Installing;

/// <summary>Every permission mode Claude Code starts in, with what it does, in the order the installer shows them.</summary>
internal static class PermissionModes
{
    public static readonly (string Mode, string Meaning)[] All =
    [
        ("default", "asks before it edits a file or runs a command. Claude Code's own default."),
        ("acceptEdits", "edits files without asking, still asks before a command."),
        ("plan", "reads and plans, changes nothing."),
        ("auto", "a classifier approves safe actions and asks about risky ones."),
        ("dontAsk", "refuses whatever is not allowed in advance, and never asks."),
        ("bypassPermissions", "runs everything without asking. Only in a sandbox you can throw away."),
    ];

    /// <summary>True when Claude Code knows <paramref name="mode"/>.</summary>
    public static bool Known(string mode) => All.Any(each => each.Mode == mode);
}
