using System.Web;

namespace BrainInstaller.Tests;

/// <summary>
/// The machine in a test: every program run is recorded and answered as it says, and every page opened is recorded.
/// A build writes the binary its project names into the folder it publishes to; the stamp is stamp-1. A consent page
/// opened is answered as the browser would once the user allows the access, unless the test says it is not or that
/// Google refuses it.
/// </summary>
internal sealed class FakeMachine : IMachine, IDisposable
{
    private readonly HttpClient browser = new();

    public List<(string Program, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string> Variables)> Runs { get; } = [];

    public List<Uri> Opened { get; } = [];

    /// <summary>The exit code of the next run of a program whose path ends so, once each.</summary>
    public Dictionary<string, int> Fails { get; } = new(StringComparer.Ordinal);

    /// <summary>The code the browser brings back from Google's consent page; null leaves the consent unanswered.</summary>
    public string? ConsentCode { get; set; } = "code-1";

    /// <summary>The error Google sends the browser back with in place of a code, such as access_denied; null sends the code.</summary>
    public string? ConsentError { get; set; }

    public List<Task<HttpResponseMessage>> Redirects { get; } = [];

    /// <summary>What happens on the machine while a build runs, before it publishes.</summary>
    public Action? WhileBuilding { get; set; }

    public IEnumerable<string> Commands => Runs.Select(run => Path.GetFileName(run.Program) + " " + string.Join(' ', run.Args));

    public Task<int> Run(string program, IReadOnlyList<string> args, string directory, IReadOnlyDictionary<string, string> variables, Action<string> line, CancellationToken cancel)
    {
        Runs.Add((program, [.. args], new Dictionary<string, string>(variables)));
        foreach (var (ending, code) in Fails)
        {
            if (program.EndsWith(ending, StringComparison.Ordinal))
            {
                Fails.Remove(ending);
                line($"{ending} failed");
                return Task.FromResult(code);
            }
        }

        if (program.EndsWith("build.sh", StringComparison.Ordinal))
        {
            line("stamp-1");
        }

        if (program.EndsWith("dotnet-guard.sh", StringComparison.Ordinal))
        {
            WhileBuilding?.Invoke();
            Publish(directory, args, line);
        }

        return Task.FromResult(0);
    }

    public void Dispose() => browser.Dispose();

    public void Open(Uri page)
    {
        Opened.Add(page);
        if (page.Host != "accounts.google.com" || ConsentCode is null)
        {
            return;
        }

        var asked = HttpUtility.ParseQueryString(page.Query);
        var said = $"code={ConsentCode}";
        if (ConsentError is not null)
        {
            said = $"error={ConsentError}";
        }

        var answer = new UriBuilder(asked["redirect_uri"]!) { Query = $"{said}&state={asked["state"]}" }.Uri;
        Redirects.Add(browser.GetAsync(answer));
    }

    private static void Publish(string checkout, IReadOnlyList<string> args, Action<string> line)
    {
        var project = args[1];
        var output = Path.Combine(checkout, args[args.ToList().IndexOf("-o") + 1]);
        var name = Path.GetFileNameWithoutExtension(project) == "Brain" ? "brain" : "brain-" + Path.GetFileNameWithoutExtension(project).ToLowerInvariant();
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, name), "#!/bin/sh\n");
        line($"  {Path.GetFileNameWithoutExtension(project)} -> {output}");
    }
}
