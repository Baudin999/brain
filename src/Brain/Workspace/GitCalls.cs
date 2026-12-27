using Brain.Windows;

namespace Brain.Workspace;

/// <summary>Git run in the folder <paramref name="root"/>, each call a record named git, with its budget.</summary>
internal sealed class GitCalls(string root, Records records)
{
    /// <summary>Runs git with <paramref name="arguments"/> as the record <paramref name="args"/>, and gives what it said, whether it said no or not.</summary>
    public Git.GitRun Try(string args, params string[] arguments) =>
        records.Time("git", args, null, () => Git.Run(root, arguments));

    /// <summary>
    /// Runs git with <paramref name="arguments"/> as the record <paramref name="args"/>. A git that says no is a refusal
    /// saying it <paramref name="failed"/>, with what git said.
    /// </summary>
    public Git.GitRun Run(string args, double? budget, string failed, params string[] arguments) =>
        RunOn(null, args, budget, failed, arguments);

    /// <summary>As <see cref="Run"/>, on the index at <paramref name="index"/>, or the repo's own when it is null.</summary>
    public Git.GitRun RunOn(string? index, string args, double? budget, string failed, params string[] arguments) =>
        records.Time("git", args, budget, () =>
        {
            var run = Git.RunWith(root, index, arguments);
            if (!run.Ok)
            {
                var said = (run.Errors.Trim() + "\n" + run.Output.Trim()).Trim();
                throw new BrainException($"git {failed}: {said}");
            }

            return run;
        });
}
