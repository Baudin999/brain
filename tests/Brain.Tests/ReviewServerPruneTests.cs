using System.Globalization;
using System.Net;
using System.Text.Json;
using Brain.Pruning;
using Brain.Serving;

namespace Brain.Tests;

/// <summary>
/// The Prune tab's calls: one scope's queue, which runs the first time the window asks for it, the user's keeps, and the
/// talk with the open agent about each candidate. Only an armed window changes anything. The talk keeps what was said
/// per candidate, so a new agent on the same candidate starts from the earlier talk, and starting an agent on another
/// candidate stops the idle one.
/// </summary>
public sealed partial class ReviewServerTests
{
    [Fact]
    public async Task PruneRunsForOneScopeAndOnlyAnArmedWindowRunsOrKeeps()
    {
        TempBrain.CommitAll(brain.Home);
        brain.WriteNode("global", "tea", "kind: information\nsubjects: [test]\nborn: 2026-10-01\n", "Tea is brewed hot");
        var token = await Trade(Launch());

        var stranger = await Send(HttpMethod.Get, "/api/prune?scope=global");
        using var before = await Pruned(await Send(HttpMethod.Get, "/api/prune?scope=global", token: token));
        var early = await Send(HttpMethod.Post, "/api/prune/run", Json(new { scope = "global" }), token: token, origin: server.Origin);
        time.Advance(WindowKeys.Arming);
        var foreign = await Send(HttpMethod.Post, "/api/prune/run", Json(new { scope = "global" }), token: token, origin: "http://evil.example");
        using var ran = await Pruned(await Send(HttpMethod.Post, "/api/prune/run", Json(new { scope = "global" }), token: token, origin: server.Origin));
        using var kept = await Pruned(await Send(HttpMethod.Post, "/api/prune/keep", Json(new { scope = "global", slug = "tea", mode = PruneKeep.DontNag }), token: token, origin: server.Origin));
        var nowhere = await Send(HttpMethod.Get, "/api/prune?scope=nowhere", token: token);
        var badMode = await Send(HttpMethod.Post, "/api/prune/keep", Json(new { scope = "global", slug = "meadow", mode = "forever" }), token: token, origin: server.Origin);

        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        Assert.Equal(JsonValueKind.Null, before.RootElement.GetProperty("ran").ValueKind);
        Assert.Equal((HttpStatusCode)425, early.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        var candidates = ran.RootElement.GetProperty("candidates").EnumerateArray().ToList();
        Assert.Equal(["global:tea", "global:meadow"], candidates.Select(one => one.GetProperty("ref").GetString()));
        Assert.Equal(["no why", "no why"], candidates.Select(one => one.GetProperty("algorithm").GetString()));
        Assert.Equal([NoWhy.Information, NoWhy.Idea], candidates.Select(one => one.GetProperty("reason").GetString()));
        Assert.Equal("Tea is brewed hot", candidates[0].GetProperty("title").GetString());
        Assert.Equal(["global:meadow"], kept.RootElement.GetProperty("candidates").EnumerateArray().Select(one => one.GetProperty("ref").GetString()));
        Assert.Equal(1, kept.RootElement.GetProperty("notNagged").GetInt32());
        Assert.Equal(6, kept.RootElement.GetProperty("nagMonths").GetInt32());
        Assert.Equal(JsonValueKind.Null, kept.RootElement.GetProperty("notCommitted").ValueKind);
        Assert.Equal("prune: keep global:tea, don't nag until 2027-04-03\n", TempBrain.Git(brain.Home, "log", "-1", "--format=%s"));
        Assert.Equal(HttpStatusCode.NotFound, nowhere.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, badMode.StatusCode);
    }

    [Fact]
    public async Task APruneTalkIsTheOpenAgentOnItsCandidateAndKeepsWhatWasSaid()
    {
        brain.WriteNode("global", "tea", "kind: information\nsubjects: [test]\n", "Tea is brewed hot");
        var token = await Trade(Launch());
        time.Advance(WindowKeys.Arming);
        await Send(HttpMethod.Post, "/api/prune/run", Json(new { scope = "global" }), token: token, origin: server.Origin);

        await SayToPrune(token, "meadow", "Does this still hold?");
        using var first = await PruneAnswered(token, "meadow");
        using var onMeadow = await Chats(token);
        await SayToPrune(token, "tea", "And this one?");
        using var onTea = await Chats(token);
        await SayToPrune(token, "meadow", "Back to the meadow.");
        using var again = await PruneAnswered(token, "meadow");
        var trail = Path.Combine(brain.Home, "cache", "prune", "global", "chats", "meadow.md");

        var said = await File.ReadAllLinesAsync(Path.Combine(brain.Root, "claude.said"));
        Assert.Equal(brain.Home, (await File.ReadAllTextAsync(Path.Combine(brain.Root, "claude.cwd"))).Trim());
        Assert.Contains("The node in view is global:meadow. Prune picked it because: " + NoWhy.Idea, said[0], StringComparison.Ordinal);
        Assert.Contains("# Ground cover", said[0], StringComparison.Ordinal);
        Assert.Contains("The user:\\n\\nDoes this still hold?", said[0], StringComparison.Ordinal);
        Assert.DoesNotContain("in an earlier talk", said[0], StringComparison.Ordinal);
        Assert.Equal(["user", "agent"], first.RootElement.GetProperty("phases").EnumerateArray().Select(phase => phase.GetProperty("who").GetString()));
        Assert.Equal(["global:meadow"], PruneAgents(onMeadow));
        Assert.Equal(["global:tea"], PruneAgents(onTea));
        var back = said.Last(line => line.Contains("Back to the meadow.", StringComparison.Ordinal));
        Assert.Contains("in an earlier talk", back, StringComparison.Ordinal);
        Assert.Contains("Does this still hold?", back, StringComparison.Ordinal);
        Assert.Equal(["user", "agent", "user", "agent"], again.RootElement.GetProperty("phases").EnumerateArray().Select(phase => phase.GetProperty("who").GetString()));
        Assert.Equal(4, Brain.Conversations.Trail.Read(trail).Count);
    }

    [Fact]
    public async Task APruneTalkNeedsWordsAndANodeOfTheScope()
    {
        var token = await Trade(Launch());
        time.Advance(WindowKeys.Arming);

        var empty = await Send(HttpMethod.Post, "/api/prune/say", Json(new { scope = "global", slug = "meadow", text = " " }), token: token, origin: server.Origin);
        var gone = await Send(HttpMethod.Post, "/api/prune/say", Json(new { scope = "global", slug = "kettle", text = "Hello" }), token: token, origin: server.Origin);
        var path = await Send(HttpMethod.Get, "/api/prune/chat?scope=global&slug=..%2F..%2Fsettings", token: token);
        var quiet = await Send(HttpMethod.Get, "/api/prune/chat?scope=global&slug=meadow", token: token);

        Assert.Equal(HttpStatusCode.Conflict, empty.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, gone.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, path.StatusCode);
        Assert.Equal(HttpStatusCode.OK, quiet.StatusCode);
        Assert.False(File.Exists(Path.Combine(brain.Root, "claude.said")));
    }

    /// <summary>
    /// The page in a real headless Chromium: on All it asks for one scope; focused on one, the queue lists each
    /// candidate with its algorithm as a chip, and the main pane holds the candidate with its reason above its title and
    /// the talk beside it. / opens the reading pane in the talk's place, Esc brings the talk back, a node opened from
    /// the search reads beside the candidate, and the next Esc closes it.
    /// </summary>
    [WindowFact]
    public async Task PrunesPageHoldsTheCandidateAndItsTalkAndTheSearchTakesTheTalksPlace()
    {
        brain.WriteNode("global", "tea", "kind: information\nsubjects: [test]\nborn: 2026-10-01\n", "Tea is brewed hot");
        await InWindow(async window =>
        {
            time.Advance(WindowKeys.Arming);
            await window.Eval("showInbox(':prune')").ConfigureAwait(false);
            var onAll = await window.Eval("document.getElementById('main').innerText").ConfigureAwait(false);
            await window.Eval("setFocus('global')").ConfigureAwait(false);
            await window.Until("document.querySelector('.prune-reason span:last-child')?.textContent ?? ''", NoWhy.Information).ConfigureAwait(false);
            await window.Until("document.querySelector('.prune-read .doc-title')?.textContent ?? ''", "Tea is brewed hot").ConfigureAwait(false);
            var queue = await window.Eval("[...document.querySelectorAll('#queue .queue-row')].map((row) => row.querySelector('.queue-title').textContent + ' ' + row.querySelector('.chip').textContent).join('|')").ConfigureAwait(false);
            var chat = await window.Eval(ChatTab + ".title").ConfigureAwait(false);
            var talkShown = await window.Eval(TalkDisplay).ConfigureAwait(false);
            await window.Eval("document.getElementById('main').focus()").ConfigureAwait(false);
            await window.Eval(Press("/", "Slash")).ConfigureAwait(false);
            var searching = await window.Eval(TalkDisplay).ConfigureAwait(false);
            var typing = await window.Eval("document.activeElement.id").ConfigureAwait(false);
            await window.Eval(Press("Escape", "Escape")).ConfigureAwait(false);
            var back = await window.Eval(TalkDisplay).ConfigureAwait(false);
            await window.Eval("shownInbox().openHit('global:meadow')").ConfigureAwait(false);
            await window.Until("document.querySelector('.beside-entry .doc-title')?.textContent ?? ''", "Ground cover").ConfigureAwait(false);
            await window.Eval(Press("Escape", "Escape")).ConfigureAwait(false);
            var closed = await window.Eval("String(document.querySelector('.beside') === null)").ConfigureAwait(false);

            Assert.Contains("Prune one scope", onAll, StringComparison.Ordinal);
            Assert.Equal("Tea is brewed hot no why|Ground cover no why", queue);
            Assert.Equal("Prune holds its own talk beside each node", chat);
            Assert.Equal("flex", talkShown);
            Assert.Equal("none", searching);
            Assert.Equal("search", typing);
            Assert.Equal("flex", back);
            Assert.Equal("true", closed);
            Assert.Empty(window.Exceptions);
        }).ConfigureAwait(false);
    }

    /// <summary>How the talk beside the candidate is displayed: flex while it is open, none while the search holds its place.</summary>
    private const string TalkDisplay = "getComputedStyle(document.querySelector('.prune-talk')).display";

    private static async Task<JsonDocument> Pruned(HttpResponseMessage reply)
    {
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        return JsonDocument.Parse(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    private static List<string?> PruneAgents(JsonDocument registry) =>
        [.. registry.RootElement.GetProperty("agents").EnumerateArray()
            .Where(agent => agent.GetProperty("kind").GetString() == AgentEntry.Prune)
            .Select(agent => agent.GetProperty("id").GetString())];

    private async Task SayToPrune(string token, string slug, string text)
    {
        var said = await Send(HttpMethod.Post, "/api/prune/say", Json(new { scope = "global", slug, text }), token: token, origin: server.Origin).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, said.StatusCode);
    }

    /// <summary>The talk about a candidate once its agent answered, followed the way the window follows it.</summary>
    private async Task<JsonDocument> PruneAnswered(string token, string slug)
    {
        var since = string.Empty;
        for (var ask = 0; ask < 50; ask++)
        {
            var reply = await Send(HttpMethod.Get, $"/api/prune/chat?scope=global&slug={slug}{since}", token: token).ConfigureAwait(false);
            var view = JsonDocument.Parse(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (!view.RootElement.GetProperty("working").GetBoolean())
            {
                return view;
            }

            since = "&since=" + view.RootElement.GetProperty("version").GetInt64().ToString(CultureInfo.InvariantCulture);
            view.Dispose();
        }

        throw new InvalidOperationException("the prune talk's agent never finished its answer");
    }
}
