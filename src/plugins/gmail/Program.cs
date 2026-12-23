using Brain.Gmail;

var stdout = Console.OpenStandardOutput();
await using (stdout.ConfigureAwait(false))
{
    return await Cli.Run(args, AccountStore.ForUser(), stdout, Console.Error, CancellationToken.None).ConfigureAwait(false);
}
