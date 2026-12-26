using System.Net;
using Brain.PluginKit;

namespace Brain.Gmail.Tests;

public sealed class AccessTokensTests
{
    [Fact]
    public async Task AnAccessTokenIsRefreshedOnceAndKeptUntilItRunsOut()
    {
        using var temp = new TempAccounts();
        using var google = new FakeGoogle();
        google.Refreshes("access-1").Refreshes("access-2");
        using var http = new HttpClient(google, disposeHandler: false);
        var clock = new FixedClock();
        using var tokens = new AccessTokens(TempAccounts.Work, temp.With(TempAccounts.Work), new GoogleOAuth(http, clock), clock);

        var first = await tokens.Current(CancellationToken.None);
        var kept = await tokens.Current(CancellationToken.None);
        clock.Now = clock.Now.AddMinutes(59.5);
        var renewed = await tokens.Current(CancellationToken.None);

        Assert.Equal(["access-1", "access-1", "access-2"], [first, kept, renewed]);
        Assert.Equal(2, google.Requests.Count);
        Assert.Contains("grant_type=refresh_token", google.Requests[0].Body, StringComparison.Ordinal);
        Assert.Contains("refresh_token=refresh-1", google.Requests[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARevokedTokenSaysToLogInAgain()
    {
        using var temp = new TempAccounts();
        using var google = new FakeGoogle();
        google.Answer(FakeGoogle.Token, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""", HttpStatusCode.BadRequest);
        using var http = new HttpClient(google, disposeHandler: false);
        var clock = new FixedClock();
        using var tokens = new AccessTokens(TempAccounts.Work, temp.With(TempAccounts.Work), new GoogleOAuth(http, clock), clock);

        var failed = await Assert.ThrowsAsync<PluginException>(() => tokens.Current(CancellationToken.None));

        Assert.Equal("Google refused the token of account work, it was revoked or expired: run brain-gmail login work <client.json> again", failed.Message);
    }

    [Fact]
    public async Task ATokenEndpointThatCannotBeReachedIsAClearFailure()
    {
        using var temp = new TempAccounts();
        using var google = new FakeGoogle();
        google.Unreachable(FakeGoogle.Token);
        using var http = new HttpClient(google, disposeHandler: false);
        var clock = new FixedClock();
        using var tokens = new AccessTokens(TempAccounts.Work, temp.With(TempAccounts.Work), new GoogleOAuth(http, clock), clock);

        var failed = await Assert.ThrowsAsync<PluginException>(() => tokens.Current(CancellationToken.None));

        Assert.Equal("could not reach Google's token endpoint for account work: Name or service not known (oauth2.googleapis.com:443)", failed.Message);
    }

    [Fact]
    public async Task AnAccountWithoutALoginFailsBeforeCallingGoogle()
    {
        using var temp = new TempAccounts();
        using var google = new FakeGoogle();
        using var http = new HttpClient(google, disposeHandler: false);
        var clock = new FixedClock();
        using var tokens = new AccessTokens(TempAccounts.Work, temp.Store, new GoogleOAuth(http, clock), clock);

        var failed = await Assert.ThrowsAsync<PluginException>(() => tokens.Current(CancellationToken.None));

        Assert.StartsWith("account work has no token", failed.Message, StringComparison.Ordinal);
        Assert.Empty(google.Requests);
    }
}
