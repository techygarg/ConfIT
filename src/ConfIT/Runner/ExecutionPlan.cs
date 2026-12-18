using System.IO;
using ConfIT.Model;
using ConfIT.Runner.Http;

namespace ConfIT.Runner;

/// <summary>
///     How one test is paced and repeated, read once from its <c>api</c> block: the number of attempts and the wait
///     between them, the pauses before and after the test, and the timeout of each attempt. Every value the
///     definition alone can get wrong is checked here, before the request, so a mistake is reported once and never
///     retried.
/// </summary>
internal sealed record ExecutionPlan(
    int Attempts, TimeSpan Interval, TimeSpan DelayBefore, TimeSpan DelayAfter, TimeSpan? Timeout)
{
    /// <param name="api">The test's <c>api</c> block, after variable injection.</param>
    /// <param name="clientTimeout">The HTTP client's own timeout; <c>api.request.timeoutMs</c> may not exceed it.</param>
    /// <exception cref="InvalidDataException">a value is missing or out of range; the message names its key</exception>
    /// <exception cref="NotSupportedException">the HTTP method is not supported</exception>
    internal static ExecutionPlan From(TestApi api, TimeSpan clientTimeout)
    {
        if (string.IsNullOrWhiteSpace(api.Request.Method))
            throw new InvalidDataException("api.request.method is missing; use GET, PUT, PATCH, POST or DELETE");
        TestHttpClient.HttpMethodOf(api.Request.Method);

        return new ExecutionPlan(
            ReadAttempts(api.Retry),
            Milliseconds(api.Retry?.IntervalMs, "api.retry.intervalMs") ?? TimeSpan.Zero,
            Milliseconds(api.DelayBeforeMs, "api.delayBeforeMs") ?? TimeSpan.Zero,
            Milliseconds(api.DelayAfterMs, "api.delayAfterMs") ?? TimeSpan.Zero,
            ReadTimeout(api.Request.TimeoutMs, clientTimeout));
    }

    private static int ReadAttempts(RetryPolicy? retry)
    {
        if (retry is null) return 1;
        if (retry.Attempts is not { } attempts)
            throw new InvalidDataException("api.retry.attempts is required when api.retry is set");
        if (attempts < 1)
            throw new InvalidDataException($"api.retry.attempts must be at least 1, got {attempts}");

        return attempts;
    }

    private static TimeSpan? Milliseconds(int? value, string key)
    {
        if (value is null) return null;
        if (value < 0)
            throw new InvalidDataException($"{key} must be 0 or more, got {value}");

        return TimeSpan.FromMilliseconds(value.Value);
    }

    private static TimeSpan? ReadTimeout(int? timeoutMs, TimeSpan clientTimeout)
    {
        if (timeoutMs is not { } milliseconds) return null;
        if (milliseconds < 1)
            throw new InvalidDataException($"api.request.timeoutMs must be at least 1, got {milliseconds}");

        var timeout = TimeSpan.FromMilliseconds(milliseconds);
        if (clientTimeout != System.Threading.Timeout.InfiniteTimeSpan && timeout > clientTimeout)
            throw new InvalidDataException(
                $"api.request.timeoutMs {milliseconds} is larger than the HttpClient's own timeout of " +
                $"{clientTimeout.TotalMilliseconds:0} ms; raise HttpClient.Timeout or lower the value");

        return timeout;
    }
}
