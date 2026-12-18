using ConfIT.Runner.Http;

namespace ConfIT.Reporting;

/// <summary>
///     Renders the request a failed test sent, and what came back, as console lines: the request, the response
///     (absent after a transport failure), the elapsed time and a <c>curl</c> command that repeats the request.
///     It reads an <see cref="HttpExchange" />, whose header values are already masked.
/// </summary>
internal static class FailureDiagnostics
{
    /// <returns>The lines of the block; empty when no request was attempted.</returns>
    internal static IReadOnlyList<string> Render(HttpExchange exchange)
    {
        if (!exchange.RequestAttempted)
            return Array.Empty<string>();

        var lines = new List<string> { TestColor.Error("Request that failed:"), $"  {exchange.Method} {exchange.Url}" };
        lines.AddRange(exchange.RequestHeaders.Select(header => $"  {header.Name}: {header.Value}"));

        if (!string.IsNullOrEmpty(exchange.RequestBody))
        {
            lines.Add("  Body:");
            lines.AddRange(exchange.RequestBody.Split('\n').Select(line => $"    {line.TrimEnd('\r')}"));
        }

        lines.Add(string.Empty);
        lines.Add(TestColor.Info("Response:"));
        if (exchange.ResponseStatus is { } status)
        {
            lines.Add($"  {status} {exchange.ResponseReason} in {Milliseconds(exchange)} ms");
            lines.AddRange(exchange.ResponseHeaders.Select(header => $"  {header.Name}: {header.Value}"));
        }
        else
        {
            lines.Add($"  none — the request failed after {Milliseconds(exchange)} ms");
        }

        lines.Add(string.Empty);
        lines.Add(TestColor.Info("curl:"));
        lines.Add($"  {Curl(exchange)}");
        lines.Add(string.Empty);
        return lines;
    }

    private static long Milliseconds(HttpExchange exchange) => (long)exchange.Elapsed.TotalMilliseconds;

    // Every argument is single-quoted, with an embedded quote written '\'' so a body or header containing one
    // stays one shell argument. Content-Length and Host are left out: curl sets them from the request itself.
    private static string Curl(HttpExchange exchange)
    {
        var parts = new List<string> { "curl", "-X", Quote(exchange.Method!), Quote(exchange.Url!) };

        foreach (var (name, value) in exchange.RequestHeaders)
            if (!name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("Host", StringComparison.OrdinalIgnoreCase))
                parts.AddRange(new[] { "-H", Quote($"{name}: {value}") });

        if (!string.IsNullOrEmpty(exchange.RequestBody))
            parts.AddRange(new[] { "--data-raw", Quote(exchange.RequestBody) });

        return string.Join(' ', parts);
    }

    private static string Quote(string argument) => $"'{argument.Replace("'", "'\\''")}'";
}
