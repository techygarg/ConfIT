using System.Net.Http;

namespace ConfIT.Runner.Http;

/// <summary>
///     One request and its response, recorded for the failure report. Header values are masked as they are
///     recorded (see <see cref="HeaderRedactor" />), so nothing downstream can print a secret by forgetting to mask.
///     Bodies and URLs are kept as sent.
/// </summary>
internal sealed class HttpExchange
{
    private readonly HeaderRedactor _redactor;
    private readonly List<(string Name, string Value)> _requestHeaders  = new();
    private readonly List<(string Name, string Value)> _responseHeaders = new();

    internal HttpExchange(HeaderRedactor redactor) => _redactor = redactor;

    /// <summary>True once a request was about to be sent; a failure before that has nothing to report.</summary>
    internal bool RequestAttempted { get; private set; }

    internal string? Method { get; private set; }

    /// <summary>Absolute, query string included.</summary>
    internal string? Url { get; private set; }

    internal string? RequestBody { get; private set; }

    internal TimeSpan Elapsed { get; private set; }

    /// <summary>Null when the request failed before a response arrived.</summary>
    internal int? ResponseStatus { get; private set; }

    internal string? ResponseReason { get; private set; }

    internal IReadOnlyList<(string Name, string Value)> RequestHeaders  => _requestHeaders;
    internal IReadOnlyList<(string Name, string Value)> ResponseHeaders => _responseHeaders;

    /// <summary>Forgets the previous attempt, so the report describes the one that ended the test.</summary>
    internal void Reset()
    {
        _requestHeaders.Clear();
        _responseHeaders.Clear();
        Method           = null;
        Url              = null;
        RequestBody      = null;
        Elapsed          = TimeSpan.Zero;
        ResponseStatus   = null;
        ResponseReason   = null;
        RequestAttempted = false;
    }

    internal void BeginRequest(string method, string url, string? body)
    {
        Method           = method;
        Url              = url;
        RequestBody      = body;
        RequestAttempted = true;
    }

    internal void RecordRequestHeaders(HttpRequestMessage request)
    {
        Record(_requestHeaders, request.Headers);
        if (request.Content is not null)
            Record(_requestHeaders, request.Content.Headers);
    }

    internal void RecordResponse(HttpResponseMessage response)
    {
        ResponseStatus = (int)response.StatusCode;
        ResponseReason = response.ReasonPhrase;
        Record(_responseHeaders, response.Headers);
        if (response.Content is not null)
            Record(_responseHeaders, response.Content.Headers);
    }

    internal void Complete(TimeSpan elapsed) => Elapsed = elapsed;

    private void Record(List<(string Name, string Value)> target, IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        foreach (var (name, values) in headers)
            target.Add((name, _redactor.Redact(name, string.Join(", ", values))));
    }
}
