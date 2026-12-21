using Brain.Gmail;

return await Cli.Run(args, AccountStore.ForUser(), Console.Error, CancellationToken.None).ConfigureAwait(false);
