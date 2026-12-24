using System.IO;
using System.Net;
using ConfIT.Model;
using Newtonsoft.Json;

namespace ConfIT.Matching;

/// <summary>
///     Runs every check one test makes on a response and returns what failed, so a single run reports everything
///     that is wrong instead of the first thing. The status code is checked first but never stops the checks that
///     follow: then the headers, the assertions, the exact response text, then the body. The mock server's call
///     failures are not here: <c>AttemptRunner</c> adds them after the response failures. <see cref="ValidateMatcher" />
///     checks the matcher block before the request is sent.
/// </summary>
internal static class ResponseVerifier
{
    /// <summary>
    ///     Every mistake a matcher block alone can show, checked before the request so it is reported once and never
    ///     retried. The class that runs these rules says what is valid, so a new kind of matcher is added here and not in
    ///     the pipeline.
    /// </summary>
    /// <exception cref="ArgumentException">a matcher, pattern or assertion is malformed or unknown</exception>
    /// <exception cref="InvalidDataException">the mode or array order is not one that exists</exception>
    internal static void ValidateMatcher(Matcher? matcher, IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        MatchSettings.From(matcher);                                   // throws for a bad mode or arrayOrder
        SemanticMatcher.ValidateSpecs(matcher?.Semantic, customMatchers);
        SemanticMatcher.ValidateSpecs(matcher?.Headers?.Semantic, customMatchers);
        AssertionEvaluator.Validate(matcher?.Assert);
        PatternRules.Validate(matcher?.Pattern, "matcher.pattern");
        PatternRules.Validate(matcher?.Headers?.Pattern, "matcher.headers.pattern");
    }

    /// <param name="actual">What the service answered.</param>
    /// <param name="expectedBody">
    ///     The expected body. Passed on its own, not read from <paramref name="expected" />, because it is the
    ///     argument a subclass's <c>BaseTest.Verify</c> override hands on.
    /// </param>
    /// <param name="expected">The test's status code, headers and matcher.</param>
    /// <param name="isSecretHeader">
    ///     Whether a header's value is a secret: a failure about one never quotes its value (see
    ///     <see cref="HeaderVerifier" />). Null means none is.
    /// </param>
    /// <returns>Every failure, in report order; empty when the response satisfies the test.</returns>
    internal static IReadOnlyList<string> Verify(
        ActualResponse actual,
        JToken? expectedBody,
        HttpTestResponse expected,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers,
        Func<string, bool>? isSecretHeader = null)
    {
        var failures = new List<string>();

        if (actual.StatusCode != expected.StatusCode)
            failures.Add($"Status code: expected {Describe(expected.StatusCode)}, " +
                         $"but the response was {Describe(actual.StatusCode)}");

        // A null value asserts that the header is absent, which the model's `Dictionary<string, string>` does not say.
        failures.AddRange(HeaderVerifier.Verify(
            expected.Headers?.ToDictionary(header => header.Key, header => (string?)header.Value),
            expected.Matcher?.Headers, actual.Headers, customMatchers, isSecretHeader));

        if (expected.Matcher?.Assert is { Count: > 0 } rules)
            failures.AddRange(AssertionEvaluator.Evaluate(
                rules, ResponseDocument.Create(actual with { Body = actual.Body.DeepClone() }),
                isSecretHeader));

        if (expected.BodyText is not null && actual.BodyText != expected.BodyText)
            failures.Add(BodyTextMismatch(expected.BodyText, actual.BodyText));

        var body = ResultMatcher.MatchResponseBody(
            actual.Body, expectedBody, expected.Matcher, customMatchers, bodyTextStated: expected.BodyText is not null);
        failures.AddRange(body.Failures);

        return failures;
    }

    // The raw text is shown JSON-escaped, so whitespace and line endings, which count, are visible.
    private static string BodyTextMismatch(string expected, string actual) =>
        MismatchText.Titled("Response bodyText mismatch:", MismatchText.ExpectedActual(Escaped(expected), Escaped(actual)));

    private static string Escaped(string text)
    {
        var json = JsonConvert.ToString(text);
        return json.Length <= 300 ? json : json[..300] + "…";
    }

    // "201 (Created)"; a number that is not a defined status code is shown on its own.
    private static string Describe(int statusCode) =>
        Enum.IsDefined(typeof(HttpStatusCode), statusCode) ? $"{statusCode} ({(HttpStatusCode)statusCode})" : $"{statusCode}";
}
