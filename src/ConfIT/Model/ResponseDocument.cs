namespace ConfIT.Model;

/// <summary>
///     The response as one document, <c>{ body, bodyText, headers, statusCode }</c> (<c>bodyText</c> is the raw
///     response text, whatever the kind), which both <c>extract</c> and
///     <c>matcher.assert</c> address with the same JSONPath (<c>$.body.id</c>, <c>$.headers.location</c>,
///     <c>$.statusCode</c>). Header names are lower-cased and each holds its first value.
/// </summary>
internal static class ResponseDocument
{
    internal static JObject Create(int statusCode, JToken body, ResponseHeaders headers, string bodyText) => new()
    {
        ["body"]       = body,
        ["bodyText"]   = bodyText,
        ["headers"]    = headers.ToDocument(),
        ["statusCode"] = statusCode
    };
}
