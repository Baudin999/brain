using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Brain.Gmail;

/// <summary>An access token and the moment it stops working.</summary>
internal sealed record AccessToken(string Value, DateTimeOffset Expires);

/// <summary>
/// Google's OAuth for an installed app: a login through the browser with a loopback redirect and PKCE, and the refresh of
/// an access token. It asks for <see cref="Scope"/> and nothing else, so Google itself refuses every write.
/// </summary>
internal sealed class GoogleOAuth(HttpClient http, TimeProvider clock)
{
    public const string Scope = "https://www.googleapis.com/auth/gmail.readonly";

    private static readonly Uri AuthEndpoint = new("https://accounts.google.com/o/oauth2/v2/auth");
    private static readonly Uri TokenEndpoint = new("https://oauth2.googleapis.com/token");

    /// <summary>
    /// Runs the login for one account: <paramref name="open"/> is handed the consent URL, Google redirects the browser to a
    /// listener on 127.0.0.1, and the code it carries is traded for a refresh token, which is returned.
    /// </summary>
    public async Task<string> Login(Account account, OAuthClient client, Func<Uri, Task> open, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(open);
        var redirect = new Uri($"http://127.0.0.1:{FreePort()}/");
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var state = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect.ToString());
        listener.Start();
        await open(ConsentUri(client, redirect, verifier, state)).ConfigureAwait(false);
        var code = await AwaitCode(listener, state, cancel).ConfigureAwait(false);

        using var token = await Token(
            account,
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = redirect.ToString(),
                ["client_id"] = client.Id,
                ["client_secret"] = client.Secret,
            },
            cancel).ConfigureAwait(false);

        return Granted(token.RootElement);
    }

    /// <summary>A fresh access token for <paramref name="account"/>, from the refresh token of its <paramref name="login"/>.</summary>
    public async Task<AccessToken> Refresh(Account account, StoredAccount login, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(login);
        try
        {
            using var token = await Token(
                account,
                new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = login.RefreshToken,
                    ["client_id"] = login.ClientId,
                    ["client_secret"] = login.ClientSecret,
                },
                cancel).ConfigureAwait(false);
            var root = token.RootElement;
            var value = root.GetProperty("access_token").GetString() ?? string.Empty;
            var seconds = root.GetProperty("expires_in").GetInt32();
            return new AccessToken(value, clock.GetUtcNow().AddSeconds(seconds));
        }
        catch (GmailException refused) when (refused.GoogleError == "invalid_grant")
        {
            throw new GmailException($"Google refused the token of account {account.Name}, it was revoked or expired: run brain-gmail login {account.Name} <client.json> again", refused) { GoogleError = refused.GoogleError };
        }
    }

    private static Uri ConsentUri(OAuthClient client, Uri redirect, string verifier, string state)
    {
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = HttpUtility.ParseQueryString(string.Empty);
        query["client_id"] = client.Id;
        query["redirect_uri"] = redirect.ToString();
        query["response_type"] = "code";
        query["scope"] = Scope;
        query["code_challenge"] = challenge;
        query["code_challenge_method"] = "S256";
        query["state"] = state;
        query["access_type"] = "offline";
        query["prompt"] = "consent";
        return new UriBuilder(AuthEndpoint) { Query = query.ToString() }.Uri;
    }

    /// <summary>Answers the browser's requests until one carries Google's answer, and returns its code.</summary>
    private static async Task<string> AwaitCode(HttpListener listener, string state, CancellationToken cancel)
    {
        while (true)
        {
            var context = await listener.GetContextAsync().WaitAsync(cancel).ConfigureAwait(false);
            var query = context.Request.QueryString;
            var error = query["error"];
            if (error is not null)
            {
                await Answer(context, HttpStatusCode.OK, "The login was refused. You can close this tab.").ConfigureAwait(false);
                throw new GmailException($"Google refused the login: {error}");
            }

            var code = query["code"];
            if (code is null)
            {
                await Answer(context, HttpStatusCode.NotFound, "Not the login.").ConfigureAwait(false);
                continue;
            }

            if (query["state"] != state)
            {
                await Answer(context, HttpStatusCode.BadRequest, "This answer is not for this login.").ConfigureAwait(false);
                throw new GmailException("the browser's answer carried another login's state; run the login again");
            }

            await Answer(context, HttpStatusCode.OK, "brain-gmail is logged in. You can close this tab.").ConfigureAwait(false);
            return code;
        }
    }

    private static async Task Answer(HttpListenerContext context, HttpStatusCode status, string text)
    {
        var body = Encoding.UTF8.GetBytes(text);
        context.Response.StatusCode = (int)status;
        context.Response.ContentType = "text/plain; charset=utf-8";
        context.Response.ContentLength64 = body.Length;
        await context.Response.OutputStream.WriteAsync(body).ConfigureAwait(false);
        context.Response.Close();
    }

    /// <summary>The refresh token of Google's answer, refused when Google granted more than read-only mail or gave none.</summary>
    private static string Granted(JsonElement token)
    {
        var scope = token.TryGetProperty("scope", out var granted) ? granted.GetString() : null;
        if (scope != Scope)
        {
            throw new GmailException($"Google granted \"{scope}\", not only {Scope}; nothing was stored");
        }

        var refresh = token.TryGetProperty("refresh_token", out var given) ? given.GetString() : null;
        if (string.IsNullOrEmpty(refresh))
        {
            throw new GmailException("Google gave no refresh token; remove brain-gmail's access at myaccount.google.com/permissions and log in again");
        }

        return refresh;
    }

    /// <summary>
    /// Posts <paramref name="form"/> to the token endpoint for <paramref name="account"/>; a refusal throws, carrying the
    /// error code Google answered, and so does a token endpoint that cannot be reached.
    /// </summary>
    private async Task<JsonDocument> Token(Account account, Dictionary<string, string> form, CancellationToken cancel)
    {
        using var content = new FormUrlEncodedContent(form);
        var reaching = $"Google's token endpoint for account {account.Name}";
        using var response = await Unreachable.Told(reaching, () => http.PostAsync(TokenEndpoint, content, cancel), cancel).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return JsonDocument.Parse(text);
        }

        throw Refused(text, response.StatusCode);
    }

    private static GmailException Refused(string text, HttpStatusCode status)
    {
        try
        {
            using var error = JsonDocument.Parse(text);
            var code = error.RootElement.GetProperty("error").GetString();
            var description = error.RootElement.TryGetProperty("error_description", out var said) ? said.GetString() : null;
            return new GmailException($"Google refused the token: {code}: {description}") { GoogleError = code };
        }
        catch (Exception unreadable) when (unreadable is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new GmailException($"Google's token endpoint answered {(int)status}");
        }
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
