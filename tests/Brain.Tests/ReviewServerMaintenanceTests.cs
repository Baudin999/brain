using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Brain.Serving;

namespace Brain.Tests;

/// <summary>
/// brain maintenance's window beside brain ui's, on the same brain serve: one window of each kind, a new one closing only
/// the older one of its own kind; a restart that moves both onto the successor in place, each on its own page; Ask
/// again, which has brain ui's window ask its sources; and the installer, which starts only from an armed session and
/// only from a checkout.
/// </summary>
public sealed partial class ReviewServerTests
{
    [Fact]
    public async Task ANewMaintenanceWindowClosesTheOlderOneAndNoWindowOfBrainUi()
    {
        var ui = await Trade(Launch());
        var older = await Trade(Launch(WindowApp.Maintenance));
        var newer = await Trade(Launch(WindowApp.Maintenance));

        var uiAfter = await Send(HttpMethod.Get, "/api/pending", token: ui);
        var olderAfter = await Send(HttpMethod.Get, "/api/pending", token: older);
        var newerAfter = await Send(HttpMethod.Get, "/api/pending", token: newer);
        var newUi = await Trade(Launch());
        var newerAfterUi = await Send(HttpMethod.Get, "/api/pending", token: newer);
        var uiAfterUi = await Send(HttpMethod.Get, "/api/pending", token: ui);

        Assert.Equal(HttpStatusCode.OK, uiAfter.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, olderAfter.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newerAfter.StatusCode);
        Assert.NotEqual(ui, newUi);
        Assert.Equal(HttpStatusCode.OK, newerAfterUi.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, uiAfterUi.StatusCode);
    }

    [Fact]
    public async Task TheMaintenanceWindowOpensOnItsOwnPageAndAWindowOfNoKindIsRefused()
    {
        var opened = await Send(HttpMethod.Post, "/api/window?window=maintenance", key: Key);
        var page = await Send(HttpMethod.Get, "/maintenance");
        var unknown = await Send(HttpMethod.Post, "/api/window?window=terminal", key: Key);

        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        Assert.StartsWith(server.Origin + "/maintenance#launch=", LaunchUrl(Assert.Single(windows)), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    /// <summary>
    /// A restart with both windows listening hands the successor a code for each, and tells each window its own page on
    /// the successor; the successor admits both codes in place of opening a window, so both windows trade theirs.
    /// </summary>
    [Fact]
    public async Task ARestartMovesBothWindowsOntoTheSuccessorEachOnItsOwnPage()
    {
        var ui = await Trade(Launch());
        var maintenance = await Trade(Launch(WindowApp.Maintenance));
        using var uiStream = await OpenEvents(ui);
        using var maintenanceStream = await OpenEvents(maintenance);
        using var uiEvents = new StreamReader(await uiStream.Content.ReadAsStreamAsync());
        using var maintenanceEvents = new StreamReader(await maintenanceStream.Content.ReadAsStreamAsync());
        await uiEvents.ReadLineAsync();
        await maintenanceEvents.ReadLineAsync();
        var opened = windows.Count;

        var restart = await Send(HttpMethod.Post, "/api/restart", key: Key);
        var uiTold = await NextEvent(uiEvents);
        var uiUrl = await uiEvents.ReadLineAsync();
        var maintenanceTold = await NextEvent(maintenanceEvents);
        var maintenanceUrl = await maintenanceEvents.ReadLineAsync();
        await serving.WaitAsync(TimeSpan.FromSeconds(5));
        var successor = new ReviewServer(brain.Env(TextReader.Null, TextWriter.Null, TextWriter.Null), port, Open, time, new OmarchyTheme(brain.Root, colorCommand: null), Successor, models, GpuWatch.None(time), installer);
        using var stopping = new CancellationTokenSource();
        var served = successor.Serve(WindowApp.Ui, stopping.Token);
        var uiLaunch = "data: " + server.Origin + "/#launch=";
        var maintenanceLaunch = "data: " + server.Origin + "/maintenance#launch=";
        Assert.NotNull(uiUrl);
        Assert.NotNull(maintenanceUrl);
        Assert.StartsWith(uiLaunch, uiUrl, StringComparison.Ordinal);
        Assert.StartsWith(maintenanceLaunch, maintenanceUrl, StringComparison.Ordinal);
        var uiMoved = await Send(HttpMethod.Post, "/api/launch", Json(new { code = uiUrl[uiLaunch.Length..] }), origin: server.Origin);
        var maintenanceMoved = await Send(HttpMethod.Post, "/api/launch", Json(new { code = maintenanceUrl[maintenanceLaunch.Length..] }), origin: server.Origin);

        Assert.Equal(HttpStatusCode.Accepted, restart.StatusCode);
        Assert.Equal("event: moved", uiTold);
        Assert.Equal("event: moved", maintenanceTold);
        Assert.Equal(opened, windows.Count);
        Assert.Equal(HttpStatusCode.OK, uiMoved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, maintenanceMoved.StatusCode);
        Assert.Empty(Directory.EnumerateFiles(new ServeFiles(brain.Home).Dir, HandedLaunch.FileName + "*"));
        await stopping.CancelAsync();
        await served.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task AskAgainFromMaintenanceHasBrainUisWindowAskItsSources()
    {
        var ui = await Trade(Launch());
        var maintenance = await Trade(Launch(WindowApp.Maintenance));
        using var stream = await OpenEvents(ui);
        using var events = new StreamReader(await stream.Content.ReadAsStreamAsync());

        var refused = await Send(HttpMethod.Post, "/api/ask", token: maintenance);
        var asked = await Send(HttpMethod.Post, "/api/ask", token: maintenance, origin: server.Origin);
        var told = await NextEvent(events);

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        using var reply = JsonDocument.Parse(await asked.Content.ReadAsStringAsync());
        Assert.Equal(1, reply.RootElement.GetProperty("windows").GetInt32());
        Assert.Equal("event: ask", told);
    }

    [Fact]
    public async Task TheInstallerStartsFromAnArmedSessionAsInstallShDoesFromTheCheckout()
    {
        var token = await Trade(Launch(WindowApp.Maintenance));

        var shown = await Send(HttpMethod.Get, "/api/installer", token: token);
        var early = await Send(HttpMethod.Post, "/api/installer", token: token, origin: server.Origin);
        time.Advance(WindowKeys.Arming);
        var started = await Send(HttpMethod.Post, "/api/installer", token: token, origin: server.Origin);

        Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
        using var view = JsonDocument.Parse(await shown.Content.ReadAsStringAsync());
        Assert.Equal(brain.Root, view.RootElement.GetProperty("checkout").GetString());
        Assert.Equal((HttpStatusCode)425, early.StatusCode);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var install = Assert.Single(installs);
        Assert.Equal(Path.Combine(brain.Root, InstallerLaunch.Script), install.Script);
        Assert.Equal(InstallerLaunch.Log(brain.Home), install.Log);
    }

    [Fact]
    public async Task WithoutACheckoutThereIsNoInstallerToStart()
    {
        installer = new InstallerLaunch(null, (script, log) => installs.Add((script, log)));
        Stop();
        Start();
        var token = await Trade(Launch(WindowApp.Maintenance));
        time.Advance(WindowKeys.Arming);

        var shown = await Send(HttpMethod.Get, "/api/installer", token: token);
        var refused = await Send(HttpMethod.Post, "/api/installer", token: token, origin: server.Origin);

        using var view = JsonDocument.Parse(await shown.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, view.RootElement.GetProperty("checkout").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("runs from a checkout of brain", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(installs);
    }

    /// <summary>The launch URL the launch file a window was opened on sends the browser to.</summary>
    private static string LaunchUrl(string file) => LaunchTarget().Match(File.ReadAllText(new Uri(file).LocalPath)).Groups[1].Value;

    [GeneratedRegex("location\\.replace\\(\"([^\"]+)\"\\)")]
    private static partial Regex LaunchTarget();
}
