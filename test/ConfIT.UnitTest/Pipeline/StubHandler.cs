using System.Collections.Concurrent;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     What the stubbed service answers. <see cref="NoContent" /> is a bare 204: no body, no Content-Type.
///     A <see cref="Headers" /> entry may be a response header (Location) or a content header (Content-Length).
/// </summary>
internal sealed record StubResponse(
    HttpStatusCode                  Status      = HttpStatusCode.OK,
    string                          Body        = "",
    string?                         ContentType = "application/json",
    IReadOnlyDictionary<string, string>? Headers = null)
{
    public static StubResponse NoContent { get; } = new(HttpStatusCode.NoContent, ContentType: null);
}

/// <summary>One request as the stub received it; the body is read eagerly because the content is disposed after sending.</summary>
internal sealed record CapturedRequest(
    HttpMethod                          Method,
    Uri                                 Uri,
    IReadOnlyDictionary<string, string> Headers,
    string?                             Body);

/// <summary>
///     Answers each request with a <see cref="StubResponse" /> and records what it was sent. One response answers every
///     call; a responder chooses per call, so a sequence, a delay (await inside it) or a transport fault (throw from it)
///     is a few lines of the test. The request is recorded before the responder runs, so a fault still counts as a call.
/// </summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<CapturedRequest, Task<StubResponse>> _respond;
    private readonly ConcurrentQueue<CapturedRequest>          _requests = new();

    public StubHandler(StubResponse response)
        : this(_ => Task.FromResult(response))
    {
    }

    public StubHandler(Func<CapturedRequest, Task<StubResponse>> respond) =>
        _respond = respond;

    public IReadOnlyList<CapturedRequest> Requests => _requests.ToArray();

    public int CallCount => _requests.Count;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var captured = await Capture(request, cancellationToken);
        _requests.Enqueue(captured);
        // A real handler stops waiting when the request is cancelled; so does the stub, or a timeout test would hang.
        return Build(await _respond(captured).WaitAsync(cancellationToken));
    }

    private static async Task<CapturedRequest> Capture(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers
            .Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(header => header.Key, header => string.Join(", ", header.Value),
                StringComparer.OrdinalIgnoreCase);

        return new CapturedRequest(request.Method, request.RequestUri!, headers, body);
    }

    private static HttpResponseMessage Build(StubResponse stub)
    {
        var message = new HttpResponseMessage(stub.Status)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(stub.Body))
        };

        if (stub.ContentType is not null)
            message.Content.Headers.TryAddWithoutValidation("Content-Type", stub.ContentType);

        foreach (var (name, value) in stub.Headers ?? new Dictionary<string, string>())
            if (!message.Headers.TryAddWithoutValidation(name, value))
                message.Content.Headers.TryAddWithoutValidation(name, value);

        return message;
    }
}
