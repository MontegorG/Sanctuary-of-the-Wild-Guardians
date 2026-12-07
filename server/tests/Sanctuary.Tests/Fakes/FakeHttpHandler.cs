using System.Net;
using System.Text;

namespace Sanctuary.Tests.Fakes;

/// <summary>Routes HTTP requests to canned responses and records what was sent.</summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly List<(Func<HttpRequestMessage, bool> Match, Func<HttpResponseMessage> Respond)> _routes = [];

    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    public FakeHttpHandler On(HttpMethod method, string pathEndsWith, HttpStatusCode status, string json) =>
        On(r => r.Method == method && r.RequestUri!.AbsolutePath.EndsWith(pathEndsWith, StringComparison.Ordinal), status, json);

    public FakeHttpHandler On(Func<HttpRequestMessage, bool> match, HttpStatusCode status, string json)
    {
        _routes.Add((match, () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") }));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        foreach (var (match, respond) in _routes)
        {
            if (match(request)) return respond();
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
    }
}
