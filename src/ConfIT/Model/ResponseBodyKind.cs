namespace ConfIT.Model;

/// <summary>
///     How a response body was read, chosen from the response <c>Content-Type</c> (see <c>ResponseBodyReader</c>).
/// </summary>
internal enum ResponseBodyKind
{
    /// <summary>No content, or only whitespace.</summary>
    Empty,

    /// <summary>JSON — including the literal <c>null</c>. The token is the parsed value.</summary>
    Json,

    /// <summary>Text (<c>text/*</c>, or no recognised type and not JSON). The token is the text as a string.</summary>
    Text,

    /// <summary>Well-formed XML. The token is its JSON conversion; the raw text is on the annotation.</summary>
    Xml,

    /// <summary>A body that contradicts its declared JSON or XML content type. The token is the raw text.</summary>
    NotJson
}
