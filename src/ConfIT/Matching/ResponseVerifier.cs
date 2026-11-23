using System.Net;
using ConfIT.Model;

namespace ConfIT.Matching;

/// <summary>
///     Runs every check one test makes on a response and returns what failed, so a single run reports everything
///     that is wrong instead of the first thing. The status code is checked first but never stops the checks that
///     follow. Later checks (headers, assertions, call verification) are added here, in report order.
/// </summary>
internal static class ResponseVerifier
{
    /// <returns>Every failure, in report order; empty when the response satisfies the test.</returns>
    internal static IReadOnlyList<string> Verify(
        int actualStatusCode,
        int expectedStatusCode,
        JToken actualBody,
        JToken? expectedBody,
        Matcher? matcher,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        var failures = new List<string>();

        if (actualStatusCode != expectedStatusCode)
            failures.Add($"Status code: expected {Describe(expectedStatusCode)}, " +
                         $"but the response was {Describe(actualStatusCode)}");

        var body = ResultMatcher.MatchResponseBody(actualBody, expectedBody, matcher, customMatchers);
        failures.AddRange(body.Failures);

        return failures;
    }

    // "201 (Created)"; a number that is not a defined status code is shown on its own.
    private static string Describe(int statusCode) =>
        Enum.IsDefined(typeof(HttpStatusCode), statusCode) ? $"{statusCode} ({(HttpStatusCode)statusCode})" : $"{statusCode}";
}
