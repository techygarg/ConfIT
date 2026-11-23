namespace ConfIT.Model;

internal enum ResponseBodyKind
{
    /// <summary>No content, or only whitespace.</summary>
    Empty,

    /// <summary>Content that parsed as JSON — including the literal <c>null</c>.</summary>
    Json,

    /// <summary>Content that did not parse as JSON.</summary>
    NotJson
}
