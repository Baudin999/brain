using Brain.Slack;

var stdout = Console.OpenStandardOutput();
await using (stdout.ConfigureAwait(false))
{
    return await Cli.Run(args, WorkspaceStore.ForUser(), TokenInput.Read, stdout, Console.Error, CancellationToken.None).ConfigureAwait(false);
}
