using System.Net;
using ConfIT.Model;

namespace ConfIT.Matching;

/// <summary>
///     Runs every check one test makes on a response and returns what failed, so a single run reports everything
///     that is wrong instead of the first thing. The status code is checked first but never stops the checks that
///     follow: then the headers, the assertions, then the body. Later checks (call verification) are added here, in
///     report order.
/// </summary>
internal static class ResponseVerifier
{
    /// <param name="actual">What the service answered.</param>
    /// <param name="expectedBody">
    ///     The expected body. Passed on its own, not read from <paramref name="expected" />, because it is the
    ///     argument a subclass's <c>BaseTest.Verify</c> override hands on.
    /// </param>
    /// <param name="expected">The test's status code, headers and matcher.</param>
    /// <returns>Every failure, in report order; empty when the response satisfies the test.</returns>
    internal static IReadOnlyList<string> Verify(
        ActualResponse actual,
        JToken? expectedBody,
        HttpTestResponse expected,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        var failures = new List<string>();

        if (actual.StatusCode != expected.StatusCode)
            failures.Add($"Status code: expected {Describe(expected.StatusCode)}, " +
                         $"but the response was {Describe(actual.StatusCode)}");

        failures.AddRange(HeaderVerifier.Verify(expected.Headers, expected.Matcher?.Headers, actual.Headers, customMatchers));

        if (expected.Matcher?.Assert is { Count: > 0 } rules)
            failures.AddRange(AssertionEvaluator.Evaluate(
                rules, ResponseDocument.Create(actual.StatusCode, actual.Body.DeepClone(), actual.Headers)));

        var body = ResultMatcher.MatchResponseBody(actual.Body, expectedBody, expected.Matcher, customMatchers);
        failures.AddRange(body.Failures);

        return failures;
    }

    // "201 (Created)"; a number that is not a defined status code is shown on its own.
    private static string Describe(int statusCode) =>
        Enum.IsDefined(typeof(HttpStatusCode), statusCode) ? $"{statusCode} ({(HttpStatusCode)statusCode})" : $"{statusCode}";
}

/// <summary>The parts of a service's answer that are verified.</summary>
internal sealed record ActualResponse(int StatusCode, JToken Body, ResponseHeaders Headers);
