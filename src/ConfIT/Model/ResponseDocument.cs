namespace ConfIT.Model;

/// <summary>
///     The response as one document, <c>{ body, bodyText, headers, statusCode }</c> (<c>bodyText</c> is the raw
///     response text, whatever the kind), which both <c>extract</c> and
///     <c>matcher.assert</c> address with the same JSONPath (<c>$.body.id</c>, <c>$.headers.location</c>,
///     <c>$.statusCode</c>). Header names are lower-cased and each holds its first value.
/// </summary>
internal static class ResponseDocument
{
    internal static JObject Create(ActualResponse actual) => new()
    {
        ["body"]       = actual.Body,
        ["bodyText"]   = actual.BodyText,
        ["headers"]    = actual.Headers.ToDocument(),
        ["statusCode"] = actual.StatusCode
    };
}
