using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace CordSharp.Testing;

/// <summary>A request the fake handler received, with the body already read (requests are disposed after sending).</summary>
public sealed record RecordedRequest(
    HttpMethod Method,
    string Path,
    string Body,
    MediaTypeHeaderValue? ContentType,
    AuthenticationHeaderValue? Authorization,
    IReadOnlyDictionary<string, string>? Headers = null)
{
    public string? Header(string name)
    {
        return Headers != null && Headers.TryGetValue(name, out string? value) ? value : null;
    }
}

/// <summary>
///     Stands in for discord.com: records every request and answers from a queue of responses, or with an empty 200
///     when the queue is empty.
/// </summary>
public sealed class FakeDiscordHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> responses = new();

    /// <summary>Answers for one path, used before the queue: for requests sent at the same time, in any order</summary>
    private readonly Dictionary<string, Func<HttpResponseMessage>> pathResponses = new();
    public List<RecordedRequest> Requests { get; } = new();

    public FakeDiscordHandler Respond(HttpStatusCode status, string body = "{}",
        Action<HttpResponseMessage>? configure = null)
    {
        responses.Enqueue(() =>
        {
            HttpResponseMessage response = new(status) { Content = new StringContent(body, Encoding.UTF8) };
            configure?.Invoke(response);
            return response;
        });
        return this;
    }

    public FakeDiscordHandler RespondJson(string json)
    {
        return Respond(HttpStatusCode.OK, json);
    }

    /// <summary>Every request to <paramref name="path" /> gets this answer, whatever the order of the requests</summary>
    public FakeDiscordHandler RespondTo(string path, HttpStatusCode status, string body = "{}")
    {
        lock (responses)
        {
            pathResponses[path] = () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) };
        }

        return this;
    }

    /// <summary>The next request fails like a dropped connection</summary>
    public FakeDiscordHandler Fail(Exception? exception = null)
    {
        responses.Enqueue(() => throw exception ?? new HttpRequestException("connection reset"));
        return this;
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // As a real handler: a cancelled request is not sent
        cancellationToken.ThrowIfCancellationRequested();
        string body = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult() ?? "";
        string path = request.RequestUri!.AbsolutePath.Replace("/api/v10", "") + request.RequestUri.Query;
        // NonValidated gives the raw strings, as they go on the wire
        Dictionary<string, string> headers = request.Headers.NonValidated.ToDictionary(h => h.Key,
            h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        lock (Requests)
        {
            Requests.Add(new RecordedRequest(request.Method, path, body, request.Content?.Headers.ContentType,
                request.Headers.Authorization, headers));
        }

        Func<HttpResponseMessage>? next;
        lock (responses)
        {
            if (!pathResponses.TryGetValue(path, out next))
            {
                responses.TryDequeue(out next);
            }
        }

        return next != null
            ? next()
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Send(request, cancellationToken));
    }
}
