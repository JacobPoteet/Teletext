using System.Net;
using System.Text;

namespace Teletext.Core.Tests;

/// <summary>Answers requests from canned bodies keyed by method and path with query, and records each one.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public List<HttpRequestMessage> Requests { get; } = [];

    public List<string> Bodies { get; } = [];

    public FakeHttp On(string method, string pathAndQuery, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes[method + " " + pathAndQuery] = _ => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return this;
    }

    public FakeHttp On(string method, string pathAndQuery, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        _routes[method + " " + pathAndQuery] = answer;
        return this;
    }

    public HttpClient Client() => new(this);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        var key = request.Method.Method + " " + request.RequestUri!.PathAndQuery;
        return _routes.TryGetValue(key, out var answer)
            ? answer(request)
            : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("no route " + key) };
    }
}
