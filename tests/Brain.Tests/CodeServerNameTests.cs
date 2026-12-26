using System.Net;
using System.Text.Json;

namespace Brain.Tests;

/// <summary>
/// A session's row is headed by its name, which <c>/rename</c> stores in the transcript, or else by the first words of
/// the user's first prompt; the user renames it with a name of letters and digits no other session carries.
/// </summary>
public sealed partial class CodeServerTests
{
    [Fact]
    public async Task ASessionIsHeadedByTheFirstWordsOfTheUsersPromptUntilTheUserNamesIt()
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();
        await Say(token, id, "hello");

        var unnamed = await ListedSession(token, id, (one) => one.TryGetProperty("title", out _));
        var renamed = await Send(HttpMethod.Post, "/api/rename", Json(new { session = id, name = "  Alpha1  " }), token: token, origin: server.Origin);
        var named = await ListedSession(token, id, (one) => one.TryGetProperty("name", out _));

        Assert.Equal("hello", unnamed.GetProperty("title").GetString());
        Assert.Equal("hello", unnamed.GetProperty("prompt").GetString());
        Assert.False(unnamed.TryGetProperty("name", out _));
        Assert.Equal(HttpStatusCode.NoContent, renamed.StatusCode);
        Assert.Contains("/rename Alpha1\"", await File.ReadAllTextAsync(Path.Combine(brain.Root, "claude.said")), StringComparison.Ordinal);
        Assert.Equal("Alpha1", named.GetProperty("name").GetString());
        Assert.Equal("Alpha1", named.GetProperty("title").GetString());
        Assert.Equal("hello", named.GetProperty("prompt").GetString());
    }

    [Fact]
    public async Task ANameWithDashesIsSentAsRenameAndTheTranscriptCarriesItAsTheSessionsName()
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();

        var renamed = await Send(HttpMethod.Post, "/api/rename", Json(new { session = id, name = "my-dash-2" }), token: token, origin: server.Origin);
        var named = await ListedSession(token, id, (one) => one.TryGetProperty("name", out _));

        Assert.Equal(HttpStatusCode.NoContent, renamed.StatusCode);
        Assert.Contains("/rename my-dash-2\"", await File.ReadAllTextAsync(Path.Combine(brain.Root, "claude.said")), StringComparison.Ordinal);
        Assert.Equal("my-dash-2", named.GetProperty("name").GetString());
        Assert.Equal("my-dash-2", named.GetProperty("title").GetString());
    }

    /// <summary>
    /// In a real browser, with real mouse input, a single click only picks a row, also the picked one, and a hurried
    /// double-click on a row not yet picked selects it and opens nothing. Only a double-click on a row already current at
    /// its first click, or F2, opens the name, and a dash is allowed in it. An unnamed session is headed by its folder.
    /// </summary>
    [WindowFact]
    public async Task ASingleClickOnlySelectsARowAndOnlyADoubleClickOrF2OpensItsNameWhichTakesDashes()
    {
        const string Field = "document.querySelector('.code-session-rename') !== null";
        var window = await Headless.Open(windows[0], Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("document.querySelector('.code-new') !== null", "true").ConfigureAwait(false);
            await StartSession().ConfigureAwait(false);
            await window.Until("document.querySelector('.code-session')?.getAttribute('aria-current')", "true").ConfigureAwait(false);
            await window.Until("document.querySelector('.code-session-title')?.textContent", "lens").ConfigureAwait(false);

            await StartSession().ConfigureAwait(false);
            await window.Until("document.querySelectorAll('.code-session').length", "2").ConfigureAwait(false);
            await window.Until("document.querySelectorAll('.code-session')[1].getAttribute('aria-current')", "true").ConfigureAwait(false);

            await window.Click(".code-session", 1).ConfigureAwait(false);
            await window.Click(".code-session", 2).ConfigureAwait(false);
            await window.Until("document.querySelector('.code-session').getAttribute('aria-current')", "true").ConfigureAwait(false);
            Assert.Equal("False", await window.Eval(Field).ConfigureAwait(false));

            await window.Click(".code-session", 1).ConfigureAwait(false);
            Assert.Equal("False", await window.Eval(Field).ConfigureAwait(false));
            await window.Click(".code-session", 2).ConfigureAwait(false);
            await window.Until(Field, "true").ConfigureAwait(false);
            await window.Eval("document.querySelector('.code-session-rename').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))").ConfigureAwait(false);
            await window.Until(Field, "false").ConfigureAwait(false);

            await window.Eval("document.querySelector('.code-session').dispatchEvent(new KeyboardEvent('keydown', { key: 'F2', bubbles: true }))").ConfigureAwait(false);
            await window.Until(Field, "true").ConfigureAwait(false);
            await window.Eval("const field = document.querySelector('.code-session-rename'); field.value = 'a-b'; field.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }))").ConfigureAwait(false);
            await window.Until("document.querySelector('.code-session-title')?.textContent", "a-b").ConfigureAwait(false);
            Assert.Contains("/rename a-b\"", await File.ReadAllTextAsync(Path.Combine(brain.Root, "claude.said")).ConfigureAwait(false), StringComparison.Ordinal);
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two words")]
    [InlineData("line\nbreak")]
    [InlineData("naïve")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890")]
    public async Task ANameThatBreaksTheRuleIsRefusedAndNothingIsSent(string name)
    {
        var token = await Trade(Code(windows[0]));
        var id = await StartSession();

        var refused = await Send(HttpMethod.Post, "/api/rename", Json(new { session = id, name }), token: token, origin: server.Origin);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.False(File.Exists(Path.Combine(brain.Root, "claude.said")));
    }

    [Fact]
    public async Task ANameAnotherSessionCarriesIsRefusedWhateverTheCase()
    {
        var token = await Trade(Code(windows[0]));
        var first = await StartSession();
        var second = await StartSession();
        await Send(HttpMethod.Post, "/api/rename", Json(new { session = first, name = "Alpha" }), token: token, origin: server.Origin);
        await ListedSession(token, first, (one) => one.TryGetProperty("name", out _));

        var refused = await Send(HttpMethod.Post, "/api/rename", Json(new { session = second, name = "aLPHA" }), token: token, origin: server.Origin);
        var again = await Send(HttpMethod.Post, "/api/rename", Json(new { session = first, name = "alpha" }), token: token, origin: server.Origin);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("another session is named", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
    }

    /// <summary>The session <paramref name="id"/> as the window lists it, once <paramref name="until"/> holds of it; it fails after a wait.</summary>
    private async Task<JsonElement> ListedSession(string token, string id, Func<JsonElement, bool> until)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (true)
        {
            var listed = await Json(await Send(HttpMethod.Get, "/api/sessions", token: token).ConfigureAwait(false)).ConfigureAwait(false);
            var one = listed.RootElement.GetProperty("sessions").EnumerateArray().Single((session) => session.GetProperty("id").GetString() == id).Clone();
            if (until(one) || DateTime.UtcNow > deadline)
            {
                Assert.True(until(one), "the session never listed as asked");
                return one;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }
    }
}
