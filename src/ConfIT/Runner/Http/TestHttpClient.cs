using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ConfIT.Contract;
using ConfIT.Model;

namespace ConfIT.Runner.Http;

public class TestHttpClient : IDisposable
{
    private readonly HttpClient _client;
    private readonly IAuthTokenProvider? _tokenProvider;

    public TestHttpClient(HttpClient client, IAuthTokenProvider? tokenProvider = null)
    {
        _client        = client ?? throw new ArgumentNullException(nameof(client));
        _tokenProvider = tokenProvider;
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    /// <summary>The header the configured auth provider sets (for masking), or null without a provider.</summary>
    internal string? AuthHeaderName => _tokenProvider?.HeaderKey();

    /// <summary>The wrapped client's own timeout, the upper limit for <c>api.request.timeoutMs</c>.</summary>
    internal TimeSpan Timeout => _client.Timeout;

    public Task<HttpResponseMessage> Execute(TestApi testApi) =>
        Execute(testApi, new HttpExchange(new HeaderRedactor(null, AuthHeaderName)));

    internal Task<HttpResponseMessage> Execute(TestApi testApi, HttpExchange exchange) =>
        Execute(testApi, exchange, timeout: null);

    /// <summary>The HTTP method a test names; the same error as <see cref="Execute(TestApi)" /> gives for an unsupported one.</summary>
    internal static HttpMethod HttpMethodOf(string method) => method.ToUpper() switch
    {
        "GET"    => HttpMethod.Get,
        "PUT"    => HttpMethod.Put,
        "PATCH"  => HttpMethod.Patch,
        "POST"   => HttpMethod.Post,
        "DELETE" => HttpMethod.Delete,
        var m    => throw new NotSupportedException($"HTTP method '{m}' is not supported.")
    };

    /// <summary>
    ///     Sends the request and records it, and the response, into <paramref name="exchange" />. A
    ///     <paramref name="timeout" /> gives up on this one send after that long with a <see cref="TimeoutException" />
    ///     naming it; without one only the wrapped client's own timeout applies, as before.
    /// </summary>
    internal async Task<HttpResponseMessage> Execute(TestApi testApi, HttpExchange exchange, TimeSpan? timeout)
    {
        if (testApi == null) throw new ArgumentNullException(nameof(testApi));

        var method = HttpMethodOf(testApi.Request.Method);

        var request = new HttpRequestMessage(method, BuildRequestUri(testApi.Request.Path, testApi.Request.Params));
        AddHeaders(request, testApi.Request.Headers);

        if (method != HttpMethod.Get && method != HttpMethod.Delete)
            request.Content = RequestBody(testApi.Request.Body);

        // The body is read from the test definition, not from the content: the content may be disposed once sent.
        exchange.BeginRequest(method.Method, AbsoluteUrl(request), BodyText(request, testApi.Request.Body));

        using var limit = timeout is { } span ? new CancellationTokenSource(span) : null;
        var timer = Stopwatch.StartNew();
        try
        {
            var response = await _client.SendAsync(request, limit?.Token ?? CancellationToken.None);
            exchange.RecordResponse(response);
            return response;
        }
        catch (OperationCanceledException exception) when (limit is { IsCancellationRequested: true })
        {
            throw new TimeoutException(
                $"The request did not complete within {timeout!.Value.TotalMilliseconds:0} ms (api.request.timeoutMs)", exception);
        }
        finally
        {
            exchange.Complete(timer.Elapsed);
            exchange.RecordRequestHeaders(request);
        }
    }

    // The URL as HttpClient resolves it against its base address, so the report shows what was really requested.
    private string AbsoluteUrl(HttpRequestMessage request)
    {
        var uri = request.RequestUri;                       // null for an empty path: the base address itself
        if (uri is null) return _client.BaseAddress?.ToString() ?? string.Empty;

        return (uri.IsAbsoluteUri || _client.BaseAddress is null ? uri : new Uri(_client.BaseAddress, uri)).ToString();
    }

    private static string? BodyText(HttpRequestMessage request, JToken? body) =>
        request.Content is null ? null : body?.ToString() ?? string.Empty;

    private void AddHeaders(HttpRequestMessage request, Dictionary<string, string>? headers)
    {
        if (headers is { Count: > 0 })
            foreach (var (name, value) in headers)
                if (!string.IsNullOrEmpty(value))
                    request.Headers.TryAddWithoutValidation(name, value);

        var token = _tokenProvider?.Token();
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.TryAddWithoutValidation(_tokenProvider!.HeaderKey(), token);
    }

    private static StringContent RequestBody(JToken? body) =>
        new(body?.ToString() ?? string.Empty, Encoding.UTF8, "application/json");

    #region Request URI

    private static string BuildRequestUri(string path, Dictionary<string, string>? queryParams)
    {
        if (queryParams is not { Count: > 0 }) return path;

        var (pathWithoutQuery, existingQuery) = SplitQuery(path);
        var keptPairs  = existingQuery
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair => !queryParams.ContainsKey(DecodedKey(pair)));
        var paramPairs = queryParams.Select(param => $"{Encode(param.Key)}={Encode(param.Value)}");

        return $"{pathWithoutQuery}?{string.Join('&', keptPairs.Concat(paramPairs))}";
    }

    private static (string Path, string Query) SplitQuery(string path)
    {
        var queryStart = path.IndexOf('?');
        return queryStart < 0 ? (path, string.Empty) : (path[..queryStart], path[(queryStart + 1)..]);
    }

    private static string DecodedKey(string queryPair)
    {
        var separator = queryPair.IndexOf('=');
        return Uri.UnescapeDataString(separator < 0 ? queryPair : queryPair[..separator]);
    }

    // Params are data, never URL syntax: escaping every reserved character keeps an extracted
    // value such as "a&admin=true" inside its own parameter instead of adding another one.
    private static string Encode(string? component) => Uri.EscapeDataString(component ?? string.Empty);

    #endregion

    public static TestHttpClient Create(string serverUrl, IAuthTokenProvider? authTokenProvider)
    {
        if (string.IsNullOrWhiteSpace(serverUrl))
            throw new ArgumentException("Server URL cannot be null or empty", nameof(serverUrl));

        return new TestHttpClient(
            new HttpClient { BaseAddress = new Uri(serverUrl) },
            authTokenProvider);
    }
}
