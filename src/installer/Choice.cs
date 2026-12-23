using Brain.Installing;

namespace BrainInstaller;

/// <summary>A CLAUDE.md or settings.json the user may have of his own, and the choice that keeps or replaces it.</summary>
internal sealed record OwnFile(string Name, string Field, Func<InstallChoices, bool?> Kept);

/// <summary>
/// The one place a choice's text becomes its value, for a flag's preset and for the window's choose alike. Each field
/// is named once here, as install.json and the window's commands spell it.
/// </summary>
internal static class Choice
{
    public const string Development = "development";
    public const string Parts = "parts";
    public const string Mode = "mode";
    public const string Data = "data";
    public const string KeepClaudeMd = "keepClaudeMd";
    public const string KeepSettings = "keepSettings";
    public const string Aot = "aot";
    public const string Gmail = "gmail";
    private const string None = "none";

    /// <summary>The user's own files brain asks replace or keep for, each with its choice.</summary>
    public static readonly IReadOnlyList<OwnFile> OwnFiles =
    [
        new("CLAUDE.md", KeepClaudeMd, choices => choices.KeepClaudeMd),
        new("settings.json", KeepSettings, choices => choices.KeepSettings),
    ];

    /// <summary>
    /// <paramref name="choices"/> with the choice <paramref name="field"/> made from <paramref name="value"/>, as typed;
    /// a field it does not know, or a value out of its range, is refused.
    /// </summary>
    // navarone: 0000272
    // navarone: 0000274
    public static InstallChoices Make(InstallChoices choices, string field, string value, string userHome)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(value);
        return field switch
        {
            Development => choices with { Development = Bool(value) },
            Parts => choices with { Parts = PartsOf(value) },
            Mode => choices with { Mode = ModeOf(value) },
            Data => choices with { Data = DataOf(value, userHome) },
            KeepClaudeMd => choices with { KeepClaudeMd = Bool(value) },
            KeepSettings => choices with { KeepSettings = Bool(value) },
            Aot => choices with { Aot = Bool(value) },
            Gmail => choices with { Gmail = ConnectionsOf(value) },
            _ => throw new InstallerException($"there is no choice {field}"),
        };
    }

    private static bool Bool(string value)
    {
        if (value is not ("true" or "false"))
        {
            throw new InstallerException($"{value} is neither true nor false");
        }

        return value == "true";
    }

    /// <summary>The parts named, each one of the harness's; none names no part.</summary>
    // navarone: 0000276
    private static string[] PartsOf(string list)
    {
        if (list == None)
        {
            return [];
        }

        var parts = list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (!InstallPlan.Parts.Contains(part, StringComparer.Ordinal))
            {
                throw new InstallerException($"{part} is no part of the harness; the parts are {string.Join(", ", InstallPlan.Parts)}, or none");
            }
        }

        return parts;
    }

    private static string ModeOf(string mode)
    {
        if (!PermissionModes.Known(mode))
        {
            throw new InstallerException($"{mode} is no permission mode of Claude Code's");
        }

        return mode;
    }

    /// <summary>A data repo's folder, ~ at its start the user's home; a relative path is refused, as it would move with the shell.</summary>
    private static string DataOf(string value, string userHome)
    {
        var path = value.Trim();
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
        {
            path = Path.Combine(userHome, path.TrimStart('~').TrimStart('/'));
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new InstallerException($"{value} is not a full path; give one such as ~/brain or /home/you/brain");
        }

        return Path.GetFullPath(path);
    }

    /// <summary>
    /// The connections, comma-separated, each its local name, lowercase-hyphenated, then optionally a colon and the
    /// account's address, and another colon and the Cloud project ID: <c>work:me@example.com:example-project-123456</c>.
    /// </summary>
    private static List<GmailChoice> ConnectionsOf(string list)
    {
        var connections = new List<GmailChoice>();
        foreach (var each in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = each.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length > 3)
            {
                throw new InstallerException($"{each} is not name, name:address or name:address:project");
            }

            var name = GmailConnections.Named(parts[0]).Name;
            var email = GmailConnections.EmailOf(parts.ElementAtOrDefault(1));
            var project = GmailConnections.ProjectOf(parts.ElementAtOrDefault(2));
            connections.Add(new GmailChoice(name, email, project));
        }

        return connections;
    }
}
