using System.Runtime.InteropServices;
using Brain.Gmail;
using Brain.Installing;
using Brain.Serving;
using BrainInstaller;

// brain's installer: one window that builds brain and its plugins, makes every change the install shows and sets up
// the Gmail connections. ./install.sh and scripts/publish.sh build it and start it.
// navarone: 0000271
if (args is ["--help"])
{
    await Console.Out.WriteLineAsync(InstallerOptions.Usage).ConfigureAwait(false);
    return 0;
}

try
{
    var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    var options = InstallerOptions.Parse(args, userHome);
    var checkout = Places.Checkout(AppContext.BaseDirectory);
    var browser = Browser.Find();
    if (browser is null)
    {
        await Console.Error.WriteLineAsync($"brain-installer: brain's installer is a window, and it needs a Chromium-family browser: Chromium, Chrome, Brave, Edge or Vivaldi. Install one, or name it in {Browser.Variable}. Nothing was changed.").ConfigureAwait(false);
        return 1;
    }

    var state = Places.State(userHome);
    var time = TimeProvider.System;
    using var http = new HttpClient();
    using var stop = new CancellationTokenSource();
    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
    {
        context.Cancel = true;
        stop.Cancel();
    });
    var theme = new OmarchyTheme(userHome, OmarchyTheme.FindCommand());
    var server = new InstallerServer(state, checkout, Console.Error, url => Browser.Open(browser, url, state, InstallerServer.App), time, theme);
    var machine = new ProcessMachine();
    var gmail = new GmailConnections(AccountStore.ForUser(), http, time, machine, server.Changed);
    var file = new ChoicesFile(options.Settings ?? ChoicesFile.DefaultPath(userHome));
    var setup = new Setup(Installation.OfCheckout(userHome, checkout), userHome, checkout, file, options, machine, gmail, time, server.Changed);
    server.Setup = setup;
    var serving = server.Serve(stop.Token);
    if (options.Publish)
    {
        setup.Publish(stop.Token);
    }
    else
    {
        _ = Task.Run(() => setup.CheckConnections(stop.Token), stop.Token);
    }

    await serving.ConfigureAwait(false);

    // A window closed while the installer builds or installs leaves no half install: the work runs to its end. An
    // install that failed, or was stopped, ends the installer with its problem and a failure.
    await setup.Running.ConfigureAwait(false);
    var ended = setup.View();
    if (ended.Status == Setup.Failed || stop.IsCancellationRequested)
    {
        await Console.Error.WriteLineAsync("brain-installer: " + (ended.Problem ?? "the installer was stopped before it was done")).ConfigureAwait(false);
        return 1;
    }

    return 0;
}
catch (InstallerException refused)
{
    await Console.Error.WriteLineAsync("brain-installer: " + refused.Message).ConfigureAwait(false);
    return 2;
}
