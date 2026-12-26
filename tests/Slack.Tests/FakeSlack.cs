using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Brain.Slack.Tests;

/// <summary>
/// Slack in a test: answers each call whose URL starts with a prefix it was given, in the order the answers were added,
/// and records every request. A call it has no answer for fails the test. No test reaches Slack.
/// </summary>
internal sealed class FakeSlack : HttpMessageHandler
{
    private const string Base = "https://slack.com/api/";

    private readonly List<(string Prefix, Func<HttpResponseMessage> Answer)> answers = [];

    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    /// <summary>Every call made, its method and arguments, without the address they share.</summary>
    public IEnumerable<string> Calls => Requests.Select(request => request.Request.RequestUri!.AbsoluteUri[Base.Length..]);

    public FakeSlack Answer(string call, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        answers.Add((call, () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));
        return this;
    }

    public FakeSlack Limits(string call, int seconds)
    {
        answers.Add((call, () =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent(string.Empty) };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            return response;
        }));
        return this;
    }

    /// <summary>Fails the next call to <paramref name="call"/> as a host that cannot be resolved.</summary>
    public FakeSlack Unreachable(string call)
    {
        answers.Add((call, () => throw new HttpRequestException("Name or service not known (slack.com:443)")));
        return this;
    }

    public FakeSlack Person(string id, string name) =>
        Answer("users.info?user=" + id, $$"""{"ok":true,"user":{"profile":{"display_name":"{{name}}"}, "real_name":"Real Name"} }""");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = string.Empty;
        if (request.Content is not null)
        {
            body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        Requests.Add((request, body));
        var url = request.RequestUri!.AbsoluteUri;
        var index = answers.FindIndex(answer => url.StartsWith(Base + answer.Prefix, StringComparison.Ordinal));
        Assert.True(index >= 0, $"no answer for {request.Method} {url}");
        var answer = answers[index].Answer;
        answers.RemoveAt(index);
        return answer();
    }
}
