using System.Diagnostics.CodeAnalysis;

namespace ConfIT.Model;

/// <summary>
///     The media type of a <c>Content-Type</c> value, and the families a response body is read by. One rule for the body
///     reader, the body checks and the header comparison.
/// </summary>
internal static class MediaType
{
    /// <summary>The part before any parameter, trimmed, its case kept so a message can quote it; null for no value.</summary>
    [return: NotNullIfNotNull(nameof(contentType))]
    internal static string? Of(string? contentType) => contentType?.Split(';')[0].Trim();

    internal static bool IsJson(string? mediaType) => IsIn(mediaType, "application/json", "text/json", "+json");

    internal static bool IsXml(string? mediaType) => IsIn(mediaType, "application/xml", "text/xml", "+xml");

    internal static bool IsText(string? mediaType) => mediaType?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsIn(string? mediaType, string application, string text, string suffix) =>
        mediaType is not null
        && (mediaType.Equals(application, StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals(text, StringComparison.OrdinalIgnoreCase)
            || mediaType.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
}
