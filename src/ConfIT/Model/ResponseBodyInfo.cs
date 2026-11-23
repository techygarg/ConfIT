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
}
