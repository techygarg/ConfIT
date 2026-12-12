using System.Text.RegularExpressions;
using ConfIT.Model;
using ConfIT.Reporting;
using Newtonsoft.Json;

namespace ConfIT.Matching;

/// <summary>
///     The body comparisons a structural diff cannot decide: a test that expects no body (an omitted or null
///     <c>response.body</c>), and a response whose body is empty or not JSON. A JSON body on both sides is
///     left to the diff.
/// </summary>
internal static class BodyPresence
{
    private const int ExcerptLength = 200;

    private static readonly string EmptyBody = TestColor.Subtle("<empty body>");

    private static readonly Regex WhitespaceRuns = new(@"\s+", RegexOptions.Compiled);

    /// <param name="textIsStated">
    ///     The test states what a text or XML response should be (<c>bodyText</c>, <c>matcher.assert</c> or
    ///     <c>matcher.semantic</c>), so an omitted <c>body</c> does not also mean "expect an empty body".
    /// </param>
    /// <returns>The failure, or null when the comparison can go on to the structural diff.</returns>
    internal static MatchResult? Check(JToken actual, JToken? expected, bool textIsStated = false) =>
        expected is null or { Type: JTokenType.Null }
            ? CheckExpectedEmpty(actual, textIsStated)
            : CheckExpectedBody(actual, expected);

    /// <summary>
    ///     True when the test expects no body, the response is text or XML (or JSON served under a text/* label), and the test states what that text should
    ///     be: the body is then not compared exactly, because the raw text is what such a test asserts. A test that
    ///     states nothing keeps the default for an omitted body, "expect an empty body".
    /// </summary>
    internal static bool IsNotCompared(JToken actual, JToken? expected, bool textIsStated) =>
        textIsStated
        && expected is null or { Type: JTokenType.Null }
        && ResponseBodyInfo.Of(actual) is { Kind: ResponseBodyKind.Text or ResponseBodyKind.Xml } or { IsTextLabelled: true };

    // A null actual is an empty body or the JSON literal null; either one is "no body".
    private static MatchResult? CheckExpectedEmpty(JToken actual, bool textIsStated) =>
        actual.Type == JTokenType.Null || IsNotCompared(actual, null, textIsStated)
            ? null
            : Mismatch(
                "expected an empty body, but the response has a body",
                expected: EmptyBody,
                actual:   Excerpt(ReceivedText(actual)),
                hint:     "response.body is omitted or null; set it to assert this body " +
                          "(use `body: {}` when matchers claim every field)");

    // Every kind is listed, and one that is not (a later text or XML kind) throws instead of falling into the
    // structural diff. A token the reader did not produce has no annotation and is plain JSON.
    private static MatchResult? CheckExpectedBody(JToken actual, JToken expected) =>
        ResponseBodyInfo.Of(actual) switch
        {
            { Kind: ResponseBodyKind.NotJson } received => NotJsonBody(received, expected),
            { Kind: ResponseBodyKind.Text } received    => TextBody(received, expected),
            { Kind: ResponseBodyKind.Empty }            => EmptyResponseBody(expected),
            { Kind: ResponseBodyKind.Json or ResponseBodyKind.Xml } or null => null,
            var unhandled                               => throw new NotSupportedException(
                $"Response body kind '{unhandled.Kind}' is not handled by BodyPresence.")
        };

    // A body that contradicts its declared type: HTML behind an application/json label, or malformed XML.
    private static MatchResult NotJsonBody(ResponseBodyInfo received, JToken expected) =>
        Mismatch(
            IsXml(received.ContentType)
                ? $"response body is not valid XML (content type: {received.ContentType})"
                : $"response body is not JSON (content type: {received.ContentType ?? "none"})",
            expected: Excerpt(expected.ToString(Formatting.None)),
            actual:   Excerpt(received.Text),
            hint:     NotJsonHint(received));

    // A DOCTYPE is refused before the XML is read (it is the route to external entities), so a body that has one is
    // reported as that, not as malformed XML.
    private static string NotJsonHint(ResponseBodyInfo received) =>
        !IsXml(received.ContentType) ? "the Content-Type says JSON, but the body is not valid JSON"
        : HasDoctype(received.Text) ? "the body declares a DOCTYPE, which is not allowed: ConfIT does not read XML " +
                                      "with a DOCTYPE, because it opens the external-entity routes"
        : "the Content-Type says XML, but the body is not well-formed XML";

    private static bool HasDoctype(string text) => text.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);

    // Text equals an expected JSON string (the diff compares them); against any other expected JSON it is a kind mismatch.
    private static MatchResult? TextBody(ResponseBodyInfo received, JToken expected) =>
        expected.Type == JTokenType.String
            ? null
            : Mismatch(
                $"response body is not JSON (content type: {received.ContentType ?? "none"}) — " +
                "a JSON body was expected, but the response was text",
                expected: Excerpt(expected.ToString(Formatting.None)),
                actual:   Excerpt(received.Text),
                hint:     "assert text with `bodyText`, or with `matcher.assert` on $.bodyText");

    private static bool IsXml(string? contentType)
    {
        var mediaType = contentType?.Split(';')[0].Trim().ToLowerInvariant();
        return mediaType is not null && (mediaType is "application/xml" or "text/xml" || mediaType.EndsWith("+xml"));
    }

    private static MatchResult EmptyResponseBody(JToken expected) =>
        Mismatch(
            "response body was empty, but the test expects a body",
            expected: Excerpt(expected.ToString(Formatting.None)),
            actual:   EmptyBody,
            hint:     "to expect an empty response, omit response.body");

    private static MatchResult Mismatch(string summary, string expected, string actual, string hint) =>
        new(false,
            $"{TestColor.Error("Response body mismatch:")}\n\n{summary}\n" +
            $"  {TestColor.Expected("expected:")} {expected}\n" +
            $"  {TestColor.Actual("actual:")}   {actual}\n" +
            $"  {TestColor.Subtle(hint)}");

    private static string ReceivedText(JToken actual) =>
        ResponseBodyInfo.Of(actual) is { Kind: ResponseBodyKind.NotJson or ResponseBodyKind.Text } received
            ? received.Text
            : actual.ToString(Formatting.None);

    private static string Excerpt(string text)
    {
        var singleLine = WhitespaceRuns.Replace(text.Trim(), " ");
        return singleLine.Length <= ExcerptLength ? singleLine : singleLine[..ExcerptLength] + "…";
    }
}
