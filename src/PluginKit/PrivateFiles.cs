using System.Globalization;

namespace Brain.PluginKit;

/// <summary>
/// A directory of JSON files that hold a plugin's logins, one file per name, outside every git repo. The directory is
/// mode 0700 and each file 0600, so only the user reads them.
/// </summary>
internal sealed class PrivateFiles(string directory)
{
    private const string Extension = ".json";
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateDir = PrivateFile | UnixFileMode.UserExecute;

    public string Directory { get; } = directory;

    /// <summary>The path <paramref name="relative"/> under <c>${XDG_CONFIG_HOME:-~/.config}</c>.</summary>
    public static string UnderConfig(string relative)
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(config))
        {
            config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(config, relative);
    }

    public string PathOf(string name) => Path.Combine(Directory, name + Extension);

    /// <summary>The name of every file, sorted.</summary>
    public IReadOnlyList<string> Names()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        var names = new List<string>();
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*" + Extension))
        {
            names.Add(Path.GetFileNameWithoutExtension(file));
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>Writes the file of <paramref name="name"/> whole, in place of what it held.</summary>
    public void Write(string name, string text)
    {
        var path = PathOf(name);
        CreateDirectory();
        var temp = path + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
        try
        {
            WritePrivate(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private void CreateDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(Directory);
            return;
        }

        System.IO.Directory.CreateDirectory(Directory, PrivateDir);
        File.SetUnixFileMode(Directory, PrivateDir);
    }

    private static void WritePrivate(string path, string text)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = PrivateFile;
        }

        using var writer = new StreamWriter(path, options);
        writer.Write(text);
    }
}
