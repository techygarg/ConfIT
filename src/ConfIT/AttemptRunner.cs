using System.Net.Http;
using System.Threading.Tasks;
using ConfIT.Contract;
using ConfIT.Matching;
using ConfIT.Model;
using ConfIT.Reporting;
using ConfIT.Runner;
using ConfIT.Runner.Http;
using ConfIT.Runner.Mock;

namespace ConfIT;

/// <summary>
///     Sends a test's request until the response passes its verification or the attempts run out, then judges the mock
///     server's calls and throws the one exception the test reports. It owns the order of the hooks around a response
///     (printing the comparison, <c>After</c>, <c>Verify</c>) and which failure wins; <c>TestPipeline</c> owns everything
///     before the first send and after the response is accepted.
/// </summary>
internal sealed class AttemptRunner
{
    private static readonly TimeSpan MockLogSettleTime = TimeSpan.FromMilliseconds(300);

    private readonly TestHttpClient _httpClient;
    private readonly HttpMockServer? _mockServer;
    private readonly TestConsole _console;
    private readonly Action<HttpResponseMessage, JToken, JToken?, TestApi> _verify;

    /// <param name="mockServer">The test's mock server, or null when the suite has none.</param>
    /// <param name="verify">
    ///     Checks one response against the expected body and throws when it does not hold: <c>BaseTest.Verify</c>, which
    ///     a consumer may override, so the call is made through the instance and not to a copy of its body.
    /// </param>
    internal AttemptRunner(
        TestHttpClient httpClient, HttpMockServer? mockServer, TestConsole console,
        Action<HttpResponseMessage, JToken, JToken?, TestApi> verify)
    {
        _httpClient = httpClient;
        _mockServer = mockServer;
        _console    = console;
        _verify     = verify;
    }

    /// <summary>
    ///     Runs the attempts and returns the accepted response. The mock server is judged once, after the last attempt:
    ///     inside the loop a `verify` count would be met by retrying. The response failures come first and the mock
    ///     failures follow in the same exception, led by the attempt count when the test was retried. Any other exception
    ///     from the loop (a transport error, a timeout, a consumer's own Verify) propagates unchanged: it must not be
    ///     disguised.
    /// </summary>
    /// <returns>The response that passed, and its body; the caller disposes the response.</returns>
    internal async Task<(HttpResponseMessage Response, JToken Body)> Run(
        TestCase testCase, ITestProcessor? testProcessor, ExecutionPlan plan, HttpExchange exchange)
    {
        (HttpResponseMessage Response, JToken Body) sent = default;
        ConfITAssertionException? responseFailure        = null;
        try
        {
            sent = await SendUntilVerified(testCase, testProcessor, plan, exchange);
        }
        catch (ConfITAssertionException failure)
        {
            responseFailure = failure;
        }
        catch (Exception exception) when (plan.Attempts > 1 && !DefinitionError.IsMarked(exception))
        {
            _console.AttemptsExhausted(plan.Attempts);
            throw;
        }

        var mockFailures = _mockServer is null
            ? new List<string>()
            : (await _mockServer.VerifyAsync(MockLogSettleTime)).ToList();

        if (responseFailure is null)
        {
            if (mockFailures.Count == 0) return sent;

            sent.Response!.Dispose();      // set: SendUntilVerified returned without throwing
            throw new ConfITAssertionException(mockFailures);
        }

        var failures = responseFailure.Failures.Concat(mockFailures).ToList();
        if (plan.Attempts > 1)
            throw new ConfITAssertionException(failures, plan.Attempts, responseFailure);
        throw mockFailures.Count == 0 ? responseFailure : new ConfITAssertionException(failures);
    }

    // Sends the request and verifies the response, again and again up to the plan's attempts. Anything that goes wrong
    // in an attempt that is not the last (a failed verification, a transport error, a timeout, whatever an overridden
    // Verify throws) ends it quietly and the next one starts after the interval, except a mistake in the test that only
    // a response could show (a DefinitionError), which ends the test at once. An earlier attempt is verified before
    // anything else, so one that fails prints nothing; the last keeps the order every test had before retries existed
    // (print the comparison, After, then Verify), so a test without retry is unchanged. After runs once, for the attempt
    // that ended the loop.
    private async Task<(HttpResponseMessage Response, JToken Body)> SendUntilVerified(
        TestCase testCase, ITestProcessor? testProcessor, ExecutionPlan plan, HttpExchange exchange)
    {
        var api          = testCase.Api;
        var expectedBody = api.Response.Body;

        for (var attempt = 1; ; attempt++)
        {
            var isLast = attempt == plan.Attempts;
            HttpResponseMessage? response = null;
            exchange.Reset();
            try
            {
                response       = await _httpClient.Execute(api, exchange, plan.Timeout);
                var actualBody = await ResponseBodyReader.Read(response);

                if (!isLast) _verify(response, actualBody, expectedBody, api);
                _console.Comparison(actualBody, expectedBody, testCase);
                testProcessor?.After(api, actualBody);
                if (isLast) _verify(response, actualBody, expectedBody, api);

                return (response, actualBody);
            }
            catch (Exception exception)
            {
                response?.Dispose();    // a failed attempt's response is never used again; its connection goes back to the pool
                if (isLast || DefinitionError.IsMarked(exception)) throw;

                await Task.Delay(plan.Interval);
            }
        }
    }
}
