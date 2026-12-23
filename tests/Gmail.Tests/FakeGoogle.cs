using System.Net;
using System.Text;

namespace Brain.Gmail.Tests;

/// <summary>
/// Google in a test: answers each request whose URL starts with a prefix it was given, in the order the answers were
/// added, and records every request. A request it has no answer for fails the test, and one it was told it cannot reach
/// throws as HttpClient does offline. Every request waits on <see cref="Hold"/> first. No test reaches Google.
/// </summary>
internal sealed class FakeGoogle : HttpMessageHandler
{
    public const string Token = "https://oauth2.googleapis.com/token";
    public const string Gmail = "https://gmail.googleapis.com/gmail/v1/users/me/";

    private readonly List<(string Prefix, HttpStatusCode Status, string? Body)> answers = [];

    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    /// <summary>What every request waits on before it is answered, so a test can look at the work while Google holds it.</summary>
    public Task Hold { get; set; } = Task.CompletedTask;

    public FakeGoogle Answer(string prefix, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        answers.Add((prefix, status, body));
        return this;
    }

    /// <summary>Fails the next request to <paramref name="prefix"/> as a host that cannot be resolved.</summary>
    public FakeGoogle Unreachable(string prefix)
    {
        answers.Add((prefix, HttpStatusCode.OK, null));
        return this;
    }

    /// <summary>Answers the next refresh with an access token good for an hour.</summary>
    public FakeGoogle Refreshes(string accessToken = "access-1") =>
        Answer(Token, $$"""{"access_token":"{{accessToken}}","expires_in":3600,"scope":"{{GoogleOAuth.Scope}}","token_type":"Bearer"}""");

    public IEnumerable<string> Urls => Requests.Select(request => request.Request.RequestUri!.AbsoluteUri);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Hold.WaitAsync(cancellationToken).ConfigureAwait(false);
        var body = string.Empty;
        if (request.Content is not null)
        {
            body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        Requests.Add((request, body));
        var url = request.RequestUri!.AbsoluteUri;
        var index = answers.FindIndex(answer => url.StartsWith(answer.Prefix, StringComparison.Ordinal));
        Assert.True(index >= 0, $"no answer for {request.Method} {url}");
        var (_, status, text) = answers[index];
        answers.RemoveAt(index);
        if (text is null)
        {
            throw new HttpRequestException("Name or service not known (oauth2.googleapis.com:443)");
        }

        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}
