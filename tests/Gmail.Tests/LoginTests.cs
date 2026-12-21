using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Web;

namespace Brain.Gmail.Tests;

/// <summary>
/// The login, with a fake browser that answers on the loopback redirect as Google would send it there, and a fake
/// token endpoint.
/// </summary>
public sealed class LoginTests : IDisposable
{
    private static readonly OAuthClient Client = new("client-id", "client-secret");

    private readonly FakeGoogle google = new();
    private readonly HttpClient http;
    private readonly HttpClient browser = new();
    private Task<HttpResponseMessage>? redirected;

    public LoginTests() => http = new HttpClient(google, disposeHandler: false);

    public void Dispose()
    {
        http.Dispose();
        browser.Dispose();
        google.Dispose();
    }

    [Fact]
    public async Task ALoginAsksForReadOnlyMailAndReturnsTheRefreshToken()
    {
        google.Answer(FakeGoogle.Token, $$"""{"access_token":"a","expires_in":3600,"refresh_token":"refresh-1","scope":"{{GoogleOAuth.Scope}}"}""");
        Uri? consent = null;

        var refresh = await new GoogleOAuth(http, TimeProvider.System).Login(TempAccounts.Work, Client, uri =>
        {
            consent = uri;
            return Consent(uri, "code-1");
        }, CancellationToken.None);

        var asked = HttpUtility.ParseQueryString(consent!.Query);
        Assert.Equal("refresh-1", refresh);
        Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", consent.GetLeftPart(UriPartial.Path));
        Assert.Equal("https://www.googleapis.com/auth/gmail.readonly", asked["scope"]);
        Assert.Equal("S256", asked["code_challenge_method"]);
        Assert.StartsWith("http://127.0.0.1:", asked["redirect_uri"], StringComparison.Ordinal);

        var traded = HttpUtility.ParseQueryString(google.Requests.Single().Body);
        Assert.Equal("code-1", traded["code"]);
        Assert.Equal(asked["code_challenge"], Challenge(traded["code_verifier"]!));
        Assert.Equal("OK", (await redirected!.ConfigureAwait(true)).StatusCode.ToString());
    }

    [Fact]
    public async Task AGrantWiderThanReadOnlyMailIsRefused()
    {
        google.Answer(FakeGoogle.Token, $$"""{"access_token":"a","expires_in":3600,"refresh_token":"r","scope":"{{GoogleOAuth.Scope}} https://mail.google.com/"}""");

        var failed = await Assert.ThrowsAsync<GmailException>(() => new GoogleOAuth(http, TimeProvider.System).Login(TempAccounts.Work, Client, uri => Consent(uri, "code-1"), CancellationToken.None));

        Assert.StartsWith("Google granted", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAnswerForAnotherLoginIsRefused()
    {
        var failed = await Assert.ThrowsAsync<GmailException>(() => new GoogleOAuth(http, TimeProvider.System).Login(TempAccounts.Work, Client, uri => Consent(uri, "code-1", "forged"), CancellationToken.None));

        Assert.Equal("the browser's answer carried another login's state; run the login again", failed.Message);
        Assert.Empty(google.Requests);
    }

    /// <summary>Sends the browser to the redirect with the code, as Google does once the user allows the access.</summary>
    private Task Consent(Uri consent, string code, string? state = null)
    {
        var asked = HttpUtility.ParseQueryString(consent.Query);
        var answer = new UriBuilder(asked["redirect_uri"]!) { Query = $"code={code}&state={state ?? asked["state"]}" }.Uri;
        redirected = browser.GetAsync(answer);
        return Task.CompletedTask;
    }

    private static string Challenge(string verifier) =>
        Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
}
