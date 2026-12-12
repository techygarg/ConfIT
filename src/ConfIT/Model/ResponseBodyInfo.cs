namespace ConfIT.Model;

/// <summary>
///     How a response body was read, attached to the <see cref="JToken" /> the reader returns. The token keeps
///     the plain JSON shape that <c>ITestProcessor.After</c>, <c>Verify</c> and <c>SaveApiResponse</c> receive,
///     while this annotation lets them tell an empty body from the JSON literal <c>null</c>, and a body that
///     was not JSON from a JSON string.
/// </summary>
internal sealed record ResponseBodyInfo(ResponseBodyKind Kind, string? ContentType, string Text)
{
    /// <summary>The annotation of a token the reader produced; null for any other token.</summary>
    internal static ResponseBodyInfo? Of(JToken token) => token.Annotation<ResponseBodyInfo>();

    /// <summary>
    ///     True when the Content-Type is a <c>text/*</c> type other than <c>text/json</c> and <c>text/xml</c>: the body
    ///     was labelled text, even when it was read as JSON because it is an object or an array.
    /// </summary>
    internal bool IsTextLabelled
    {
        get
        {
            var mediaType = ContentType?.Split(';')[0].Trim().ToLowerInvariant();
            return mediaType is not null && mediaType.StartsWith("text/") && mediaType is not ("text/json" or "text/xml");
        }
    }

    /// <summary>The raw response text of a token the reader produced; for any other token, its compact JSON.</summary>
    internal static string TextOf(JToken token) =>
        Of(token)?.Text ?? (token.Type == JTokenType.Null ? string.Empty : token.ToString(Newtonsoft.Json.Formatting.None));
}
