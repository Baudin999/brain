using Brain.PluginKit;

namespace Brain.Slack.Tests;

public sealed class ThreadIdTests
{
    [Theory]
    [InlineData("C0123ABCDEF/1765789200.123456")]
    [InlineData("https://example.slack.com/archives/C0123ABCDEF/p1765789200123456")]
    [InlineData("https://example.slack.com/archives/C0123ABCDEF/p1765799999000100?thread_ts=1765789200.123456&cid=C0123ABCDEF")]
    [InlineData("https://example.enterprise.slack.com/archives/C0123ABCDEF/p1765789200123456/")]
    public void AnIdAndAMessageLinkNameTheirThread(string text)
    {
        Assert.Equal("C0123ABCDEF/1765789200.123456", ThreadId.Parse(text).ToString());
    }

    [Theory]
    [InlineData("C0123ABCDEF")]
    [InlineData("C0123ABCDEF/today")]
    [InlineData("C0123ABCDEF/1.2&limit=1")]
    [InlineData("http://example.slack.com/archives/C0123ABCDEF/p1765789200123456")]
    [InlineData("https://example.com/archives/C0123ABCDEF/p1765789200123456")]
    [InlineData("https://notslack.com/archives/C0123ABCDEF/p1765789200123456")]
    [InlineData("https://example.slack.com/archives/C0123ABCDEF")]
    public void AnythingElseIsRefused(string text)
    {
        var refused = Assert.Throws<PluginException>(() => ThreadId.Parse(text));

        Assert.Equal("what to fetch is neither a thread, <channel-id>/<thread-ts>, nor a link to a Slack message", refused.Message);
    }
}
