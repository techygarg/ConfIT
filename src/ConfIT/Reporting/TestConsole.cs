using System.IO;
using ConfIT.Model;
using ConfIT.Runner.Http;

namespace ConfIT.Reporting;

/// <summary>
///     What one test class instance prints about its tests, kept in a buffer and written in a single call at
///     <see cref="Flush" />. The console is the single channel for structured test output (header, bodies, matchers):
///     ITestOutputHelper is intentionally not used for it, because both xUnit's failure reporter and MSBuild's error
///     reporter replay it, which shows the same text twice. One write per test keeps a parallel test's block from
///     interleaving with this one, since <see cref="Console.Out" /> is synchronised. The buffer belongs to the
///     instance, not to the test: a skip line is only buffered, and goes out with the next test that runs here.
/// </summary>
internal sealed class TestConsole
{
    /// <summary>The heavy and light rules that frame a test's block, and the suite summary.</summary>
    internal const string HeavyRule = "══════════════════════════════════════════════════════";
    internal const string LightRule = "──────────────────────────────────────────────────────";

    private readonly List<string> _lines = new();
    private readonly Func<TextWriter?> _writer;

    /// <param name="writer">
    ///     Where <see cref="Flush" /> writes, asked for at that moment, since a test harness sets it after the instance
    ///     is built; null means <see cref="Console.Out" />.
    /// </param>
    internal TestConsole(Func<TextWriter?> writer) => _writer = writer;

    internal void Header(string testName)
    {
        _lines.Add(TestColor.Structure(HeavyRule));
        _lines.Add($"  {TestColor.Structure("▶")}  {TestColor.Emphasis(testName)}");
        _lines.Add(TestColor.Structure(HeavyRule));
        _lines.Add(string.Empty);
    }

    internal void Skipped(string message) => _lines.Add(TestColor.Subtle(message));

    /// <summary>The response next to the expected body, and the matchers and tags that judge it.</summary>
    internal void Comparison(JToken actualBody, JToken? expectedBody, TestCase test)
    {
        var matcher = test.Api.Response.Matcher;

        _lines.Add($"{TestColor.Info("Actual:")}   {actualBody}");
        _lines.Add(string.Empty);
        _lines.Add($"{TestColor.Expected("Expected:")} {expectedBody}");
        if (matcher?.Semantic?.Count > 0)
            _lines.Add(TestColor.Subtle($"Semantic: {Braced(matcher.Semantic.Select(pair => $"{pair.Key} : {pair.Value}"))}"));
        if (matcher?.Pattern?.Count > 0)
            _lines.Add(TestColor.Subtle($"Pattern:  {Braced(matcher.Pattern.Select(pair => $"{pair.Key} : {pair.Value}"))}"));
        if (matcher?.Ignore?.Count > 0)
            _lines.Add(TestColor.Subtle($"Ignore:   {Braced(matcher.Ignore)}"));
        if (test.Tags?.Count > 0)
            _lines.Add(TestColor.Subtle($"Tags:     {Braced(test.Tags)}"));
        _lines.Add(string.Empty);
    }

    /// <summary>Says that the error printed next is the last attempt's, after a retried test gave up.</summary>
    internal void AttemptsExhausted(int attempts) =>
        _lines.Add(TestColor.Error($"Failed after {attempts} attempts; the last attempt's error follows"));

    /// <summary>The request a failed test sent and what came back; nothing when no request was attempted.</summary>
    internal void Failure(HttpExchange exchange) => _lines.AddRange(FailureDiagnostics.Render(exchange));

    internal void Footer()
    {
        _lines.Add(TestColor.Subtle(LightRule));
        _lines.Add(string.Empty);
    }

    /// <summary>Writes everything buffered, in one call, and empties the buffer.</summary>
    internal void Flush()
    {
        if (_lines.Count > 0)
            (_writer() ?? Console.Out).Write(string.Join(Environment.NewLine, _lines) + Environment.NewLine);
        _lines.Clear();
    }

    private static string Braced(IEnumerable<string> items) => "{" + string.Join(", ", items) + "}";
}
