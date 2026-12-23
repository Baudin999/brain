using System.Text.Json;
using Brain.Serving;

namespace Brain.Tests;

/// <summary>
/// The Usage tab of brain's window: brain serve brings the record of sessions up to date with the transcripts and sums
/// it for me and my AI and per project, for every login or the one the window names; the tab draws each level with the
/// stylebook's usage components, and a project opens to its sessions.
/// </summary>
public sealed partial class ReviewServerTests
{
    private const string UsageAccount = "aaaaaaaa-1111-4111-8111-111111111111";
    private const string UsageOrganization = "cccccccc-3333-4333-8333-333333333333";

    /// <summary>Writes a session of the project <paramref name="cwd"/> into the test's transcripts, as Claude Code keeps it.</summary>
    private void UsageSession(string id, string account, string cwd)
    {
        var folder = Path.Combine(brain.Transcripts, cwd.Replace('/', '-'));
        Directory.CreateDirectory(folder);
        var usage = """{"input_tokens":10,"output_tokens":50,"cache_creation_input_tokens":100,"cache_read_input_tokens":890}""";
        File.WriteAllLines(Path.Combine(folder, id + ".jsonl"),
        [
            $$"""{"type":"session-owner","accountUuid":"{{account}}","organizationUuid":"{{UsageOrganization}}","sessionId":"{{id}}"}""",
            $$$"""{"type":"user","cwd":"{{{cwd}}}","timestamp":"2026-12-01T10:00:00Z","message":{"role":"user","content":"go"}}""",
            $$$"""{"type":"assistant","timestamp":"2026-12-01T10:00:05Z","message":{"id":"m-{{{id}}}","model":"claude-opus-5-5","usage":{{{usage}}},"content":[]}}""",
        ]);
    }

    [Fact]
    public async Task TheUsageOverviewSumsTheRecordForEveryLoginOrTheOneItNames()
    {
        var token = await Trade(Launch());
        UsageSession("55555555-0000-4000-8000-000000000001", UsageAccount, "/home/u/lens");
        UsageSession("55555555-0000-4000-8000-000000000002", "bbbbbbbb-2222-4222-8222-222222222222", "/home/u/lens");

        using var all = JsonDocument.Parse(await (await Send(HttpMethod.Get, "/api/usage", token: token)).Content.ReadAsStringAsync());
        var one = $"{UsageAccount}:{UsageOrganization}";
        using var mine = JsonDocument.Parse(await (await Send(HttpMethod.Get, "/api/usage?account=" + Uri.EscapeDataString(one), token: token)).Content.ReadAsStringAsync());

        Assert.Equal(100, all.RootElement.GetProperty("total").GetProperty("usage").GetProperty("output").GetInt64());
        Assert.Equal(2, all.RootElement.GetProperty("accounts").GetArrayLength());
        Assert.Equal(50, mine.RootElement.GetProperty("total").GetProperty("usage").GetProperty("output").GetInt64());
        Assert.Equal("lens", mine.RootElement.GetProperty("projects")[0].GetProperty("name").GetString());
        Assert.True(File.Exists(Path.Combine(brain.Home, "usage", "sessions-2026-12.jsonl")));
    }

    /// <summary>brain serve writes the record at its start, before the Usage tab reads it, so a pruned transcript is kept.</summary>
    [Fact]
    public async Task BrainServeBringsTheRecordUpToDateWhenItStarts()
    {
        UsageSession("77777777-0000-4000-8000-000000000001", UsageAccount, "/home/u/lens");
        var record = Path.Combine(brain.Home, "usage", "sessions-2026-12.jsonl");

        Stop();
        Start();
        var waited = 0;
        while (!File.Exists(record) && waited < 100)
        {
            await Task.Delay(50);
            waited++;
        }

        Assert.Contains("77777777-0000-4000-8000-000000000001", await File.ReadAllTextAsync(record), StringComparison.Ordinal);
    }

    [WindowFact]
    public async Task TheUsageTabDrawsMeAndMyAIAndOpensAProjectToItsSessions()
    {
        UsageSession("66666666-0000-4000-8000-000000000001", UsageAccount, "/home/u/lens");
        UsageSession("66666666-0000-4000-8000-000000000002", UsageAccount, "/home/u/lens");
        TempBrain.CommitAll(brain.Home);
        await InWindow(WindowApp.Maintenance, async window =>
        {
            time.Advance(WindowKeys.Arming);
            await window.Eval("showInbox(':usage')").ConfigureAwait(false);
            await window.Until("document.querySelector('#main .doc-title')?.textContent", "Me and my AI").ConfigureAwait(false);
            await window.Until("document.querySelector('#main .usage-totals-big')?.textContent", "89%").ConfigureAwait(false);
            await window.Until("String(document.querySelectorAll('#main .usage-bar-part').length)", "4").ConfigureAwait(false);

            await window.Eval("[...document.querySelectorAll('#queue .queue-item')].find((one) => one.textContent.includes('lens')).click()").ConfigureAwait(false);
            await window.Until("document.querySelector('#main .doc-title')?.textContent", "lens").ConfigureAwait(false);
            await window.Until("String(document.querySelectorAll('#main .usage-rows-row[data-kind=\"session\"]').length)", "2").ConfigureAwait(false);

            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }).ConfigureAwait(false);
    }
}
