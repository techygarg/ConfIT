using Newtonsoft.Json;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;

namespace ConfIT.Runner.Mock;

internal static class BuilderExtension
{
    public static IRequestBuilder WithBodyIfProvided(this IRequestBuilder builder, JToken? body)
    {
        if (body is not null && body.Type != JTokenType.Null)
            builder.WithBody(JsonBodyMatcher(body));

        return builder;
    }

    /// <summary>
    ///     How a stub's request body is matched, and a <c>verify</c> body narrows the counted calls: the call's body must
    ///     equal it, so a text value is the text itself (not a regular expression, so <c>cat</c> does not accept
    ///     <c>concatenate</c> and <c>a+b@x.com</c> matches itself) and field names and values are case-sensitive.
    /// </summary>
    /// <remarks>
    ///     Both WireMock flags are off: <c>ignoreCase</c> and <c>regex</c> are separate, and switching off only the
    ///     regex flag leaves values ignoring case. WireMock parses the outbound request with Newtonsoft's defaults, which
    ///     turn an ISO-date-looking string into a Date, while ConfIT reads test files with dates left as text. The
    ///     expected body is read the WireMock way here, so the two sides agree on what a date is and a stub expecting
    ///     <c>"2026-01-15T10:30:00Z"</c> still matches it (two spellings of one instant are the same date).
    /// </remarks>
    internal static JsonMatcher JsonBodyMatcher(JToken body) =>
        new(MatchBehaviour.AcceptOnMatch, JToken.Parse(body.ToString(Formatting.None)), false, false);

    public static IRequestBuilder WithQueryParams(this IRequestBuilder builder, Dictionary<string, string>? queryParams)
    {
        if (queryParams is { Count: > 0 })
            foreach (var (key, value) in queryParams)
                builder.WithParam(key.Trim(), new ExactMatcher(value.Trim()));

        return builder;
    }

    public static IRequestBuilder WithHeaders(this IRequestBuilder builder, Dictionary<string, string>? headers)
    {
        if (headers is { Count: > 0 })
            foreach (var (key, value) in headers)
                builder.WithHeader(key.Trim(), new ExactMatcher(value.Trim()));

        return builder;
    }

    public static IResponseBuilder WithBodyIfProvided(this IResponseBuilder builder, JToken? body)
    {
        // A number or boolean is written as JSON (`true`, `1.5` in any culture); a string stays the raw text it always
        // was (`bodyText` is the way to send text); an object or array is its JSON.
        if (body != null && body.Type != JTokenType.Null)
            builder.WithBody(body is JValue { Type: not JTokenType.String } ? body.ToString(Formatting.None) : body.ToString());

        return builder;
    }

    public static IResponseBuilder WithHeadersIfProvided(this IResponseBuilder builder,
        Dictionary<string, string>? headers)
    {
        if (headers is { Count: > 0 })
            foreach (var (key, value) in headers)
                builder.WithHeader(key.Trim(), value.Trim());

        return builder;
    }
}
