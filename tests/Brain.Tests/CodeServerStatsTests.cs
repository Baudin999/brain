using System.Net;

namespace Brain.Tests;

/// <summary>
/// The statistics panel in brain code's window: a toggle of the views strip shows it over a session's conversation, it
/// draws the totals of the open agent and the agents it sent with the stylebook's usage components, and its switch breaks
/// them up by agent; the server keeps both choices and refuses a choice it does not know.
/// </summary>
public sealed partial class CodeServerTests
{
    [WindowFact]
    public async Task TheStatisticsPanelShowsTheSessionsTotalsAndBreaksThemUpByAgent()
    {
        var id = Guid.NewGuid().ToString("D");
        var usage = """{"input_tokens":10,"output_tokens":50,"cache_creation_input_tokens":100,"cache_read_input_tokens":890}""";
        WriteTranscript("q", id, $$$"""{"type":"user","cwd":"{{{project}}}","message":{"role":"user","content":"build it"}}""", $$$"""{"type":"assistant","timestamp":"{{{Stamp(1)}}}","message":{"id":"m1","model":"claude-opus-5-5","usage":{{{usage}}},"content":[{"type":"text","text":"On it."}]}}""", """{"type":"system","subtype":"compact_boundary"}""");
        var agents = Path.Combine(config, "projects", "q", id, "subagents");
        Directory.CreateDirectory(agents);
        await Agent(agents, "b1", """{"agentType":"builder","toolUseId":"toolu_b","description":"Build the lens","finished":true}""", $$$"""{"type":"assistant","timestamp":"{{{Stamp(2)}}}","message":{"id":"m2","model":"claude-sonnet-5-5","usage":{{{usage}}},"content":[{"type":"text","text":"Built."}]}}""").ConfigureAwait(false);
        var window = await Headless.Open(windows[0], Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("document.querySelector('.code-new') !== null", "true").ConfigureAwait(false);
            await Send(HttpMethod.Post, "/api/key/start", Json(new { agent = "brain", cwd = project, resume = id }), key: Key()).ConfigureAwait(false);
            await window.Until("document.querySelector('.code-head') !== null", "true").ConfigureAwait(false);
            Assert.Equal("true", await window.Eval("String(document.querySelector('.stats') === null)").ConfigureAwait(false));

            await window.Eval("[...document.querySelectorAll('.strip button')].find((one) => one.textContent.trim() === 'Statistics').click()").ConfigureAwait(false);
            await window.Until("document.querySelector('.stats .usage-totals-big')?.textContent", "89%").ConfigureAwait(false);
            await window.Until("document.querySelector('.stats .usage-bar-part[data-part=\"cacheRead\"]').getBoundingClientRect().width > 0", "true").ConfigureAwait(false);

            await window.Eval("[...document.querySelectorAll('.stats .segmented button')].find((one) => one.textContent === 'Apart').click()").ConfigureAwait(false);
            await window.Until("document.querySelectorAll('.stats .usage-rows-row').length", "2").ConfigureAwait(false);
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task TheStatisticsChoicesAreKeptAndAnUnknownOneIsRefused()
    {
        var token = await Trade(Code(windows[0]));

        var kept = await Send(HttpMethod.Post, "/api/settings", Json(new { tools = true, brain = true, agents = "flow", beside = false, stats = true, totals = "apart" }), token: token, origin: server.Origin);
        var refused = await Send(HttpMethod.Post, "/api/settings", Json(new { tools = true, brain = true, agents = "flow", beside = false, stats = true, totals = "sideways" }), token: token, origin: server.Origin);
        var read = await Send(HttpMethod.Get, "/api/settings", token: token, origin: server.Origin);

        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("\"totals\":\"apart\"", await read.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
