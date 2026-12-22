using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrainInstaller;

/// <summary>
/// Every choice an install makes, as <c>install.json</c> keeps it: user or development, the parts of the harness a
/// development install links to the checkout, the permission mode, where the personal files go, whether to keep the
/// user's own CLAUDE.md and settings.json, whether to build Native AOT, and each Gmail connection. A choice not made yet
/// is null. It holds no secret: a connection's client and token stay in brain-gmail's own directory.
/// </summary>
internal sealed record InstallChoices
{
    public bool? Development { get; init; }

    public IReadOnlyList<string>? Parts { get; init; }

    public string? Mode { get; init; }

    public string? Data { get; init; }

    public bool? KeepClaudeMd { get; init; }

    public bool? KeepSettings { get; init; }

    public bool? Aot { get; init; }

    public IReadOnlyList<GmailChoice>? Gmail { get; init; }

    /// <summary>These choices, each one <paramref name="over"/> makes taking its place.</summary>
    public InstallChoices With(InstallChoices over)
    {
        ArgumentNullException.ThrowIfNull(over);
        return new InstallChoices
        {
            Development = over.Development ?? Development,
            Parts = over.Parts ?? Parts,
            Mode = over.Mode ?? Mode,
            Data = over.Data ?? Data,
            KeepClaudeMd = over.KeepClaudeMd ?? KeepClaudeMd,
            KeepSettings = over.KeepSettings ?? KeepSettings,
            Aot = over.Aot ?? Aot,
            Gmail = over.Gmail ?? Gmail,
        };
    }
}

/// <summary>
/// One Gmail connection as install.json keeps it: its local name, the address of the Google account it reads and the
/// ID of the Cloud project its OAuth client lives in. Neither is a secret; null is not given yet.
/// </summary>
internal sealed record GmailChoice(string Name, string? Email = null, string? Project = null);

/// <summary>The file the choices are kept in: <c>${XDG_CONFIG_HOME:-~/.config}/brain/install.json</c>, or the one <c>--settings</c> names.</summary>
internal sealed class ChoicesFile(string path)
{
    public string Path { get; } = path;

    /// <summary>The default file, under XDG_CONFIG_HOME or ~/.config.</summary>
    public static string DefaultPath(string userHome)
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(config))
        {
            config = System.IO.Path.Combine(userHome, ".config");
        }

        return System.IO.Path.Combine(config, "brain", "install.json");
    }

    /// <summary>True once an install stored its choices here.</summary>
    public bool Exists => File.Exists(Path);

    /// <summary>The stored choices; none when the file is missing, and a refusal that names the file when it does not read.</summary>
    public InstallChoices Load()
    {
        if (!File.Exists(Path))
        {
            return new InstallChoices();
        }

        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(Path), InstallerJson.Default.InstallChoices) ?? new InstallChoices();
        }
        catch (JsonException unreadable)
        {
            throw new InstallerException($"{Path} is not the installer's choices: {unreadable.Message}");
        }
    }

    /// <summary>Writes <paramref name="choices"/> whole, in place of what the file held.</summary>
    public void Save(InstallChoices choices)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(choices, InstallerJson.Default.InstallChoices) + "\n");
        File.Move(temp, Path, overwrite: true);
    }
}

/// <summary>A refusal the installer tells the user as it is: a bad flag, an unreadable choices file or a command it cannot run now.</summary>
internal sealed class InstallerException : Exception
{
    public InstallerException()
    {
    }

    public InstallerException(string message)
        : base(message)
    {
    }

    public InstallerException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>The JSON the installer reads and writes: install.json and the window's queries and commands.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(InstallChoices))]
[JsonSerializable(typeof(InstallerView))]
[JsonSerializable(typeof(InstallerCommand))]
internal sealed partial class InstallerJson : JsonSerializerContext;
