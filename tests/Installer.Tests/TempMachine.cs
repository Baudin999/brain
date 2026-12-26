using Brain.Installing;
using Brain.Search;

namespace BrainInstaller.Tests;

/// <summary>
/// A machine in a temp directory: a checkout of brain with a plugin, Claude Code's config, the CLI's link, the data
/// repo, the installer's choices and brain-gmail's tokens, each in a folder of its own, removed with the test. The
/// prerequisites are empty files on a PATH of its own, and the model's mirror does not exist, so its download fails
/// and the install goes on.
/// </summary>
internal sealed class TempMachine : IDisposable
{
    public TempMachine()
    {
        Root = Directory.CreateTempSubdirectory("brain-installer-").FullName;
        Checkout = Path.Combine(Root, "brain");
        Directory.CreateDirectory(Path.Combine(Checkout, "harness"));
        File.WriteAllText(Path.Combine(Checkout, "harness", "settings.json"), "{}");
        Directory.CreateDirectory(Path.Combine(Checkout, "bin"));
        File.WriteAllText(Path.Combine(Checkout, "bin", "brain"), "#!/bin/sh\n");
        Directory.CreateDirectory(Path.Combine(Checkout, "src", "plugins", "gmail"));
        File.WriteAllText(Path.Combine(Checkout, "src", "plugins", "gmail", "Gmail.csproj"), "<Project />");
        Directory.CreateDirectory(Path.Combine(Checkout, "src", "plugins", "notes"));
        var tools = Path.Combine(Root, "tools");
        Directory.CreateDirectory(tools);
        foreach (var tool in new[] { "git", "jq", "claude" })
        {
            File.WriteAllText(Path.Combine(tools, tool), string.Empty);
        }

        At = new Installation(
            Path.Combine(Root, "claude"),
            Path.Combine(Root, "local-bin"),
            Path.Combine(Root, "config", "brain", "guard"),
            Data,
            Path.Combine(Checkout, "cache", "model"),
            EmbedderProfiles.All,
            new Uri(Path.Combine(Root, "no-mirror")).AbsoluteUri,
            Checkout,
            PackagedHarness: null,
            tools,
            Port: 1);
    }

    public string Root { get; }

    public string Checkout { get; }

    public Installation At { get; }

    /// <summary>The user's home folder, where ~ in a choice points.</summary>
    public string Home => Root;

    public string Data => Path.Combine(Root, "data");

    public string Choices => Path.Combine(Root, "config", "brain", "install.json");

    public string Tokens => Path.Combine(Root, "config", "brain", "gmail");

    /// <summary>The directory that held the tokens before.</summary>
    public string FormerTokens => Path.Combine(Root, "config", "brain-gmail");

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
