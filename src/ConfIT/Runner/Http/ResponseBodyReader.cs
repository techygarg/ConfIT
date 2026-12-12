using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using ConfIT.Model;
using ConfIT.Reader;
using Newtonsoft.Json;

namespace ConfIT.Runner.Http;

/// <summary>
///     Reads a response body into the <see cref="JToken" /> the rest of the pipeline works with, annotated with
///     how it was read (<see cref="ResponseBodyInfo" />): an empty or whitespace-only body is JSON null, JSON is
///     parsed, XML is converted to JSON, text is a string (unless it is a JSON object or array), and a body that contradicts its JSON or XML content type
///     is its raw text as a string. The raw text is always on the annotation. Reading never throws on content — not even for a
///     <c>charset</c> .NET does not know, which is read as UTF-8 — so the status code is always checked before
///     the body is looked at.
/// </summary>
internal static class ResponseBodyReader
{
    internal static async Task<JToken> Read(HttpResponseMessage response)
    {
        var text         = await ReadText(response.Content);
        var contentType  = response.Content.Headers.ContentType?.ToString();
        var (body, kind) = Parse(text, response.Content.Headers.ContentType?.MediaType);

        body.AddAnnotation(new ResponseBodyInfo(kind, contentType, text));
        return body;
    }

    // ReadAsStringAsync throws InvalidOperationException (wrapping the ArgumentException from Encoding.GetEncoding)
    // for a charset .NET cannot resolve. That would surface before the status is checked, so the buffered bytes are
    // decoded as UTF-8 instead; invalid sequences become U+FFFD rather than an error.
    private static async Task<string> ReadText(HttpContent content)
    {
        try
        {
            return await content.ReadAsStringAsync();
        }
        catch (InvalidOperationException exception) when (exception.InnerException is ArgumentException)
        {
            return Encoding.UTF8.GetString(await content.ReadAsByteArrayAsync());
        }
    }

    private enum Declared { Unknown, Json, Xml, Text }

    // The kind follows the media type of Content-Type (parameters and case ignored). Without a recognised type the
    // body is JSON if it parses and text otherwise, so a service that omits the header keeps behaving as before. A
    // text/* body that is a JSON object or array is JSON too: services label JSON text/plain or text/html more often
    // than they send text that happens to be an object. A text/* scalar ("42", "true") stays text.
    private static (JToken Body, ResponseBodyKind Kind) Parse(string text, string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(text))
            return (JValue.CreateNull(), ResponseBodyKind.Empty);

        return Declare(mediaType) switch
        {
            Declared.Json => TryJson(text) is { } json
                ? (json, ResponseBodyKind.Json)
                : (new JValue(text), ResponseBodyKind.NotJson),
            Declared.Xml => TryXml(text) is { } xml
                ? (xml, ResponseBodyKind.Xml)
                : (new JValue(text), ResponseBodyKind.NotJson),
            Declared.Text => TryJson(text) is JContainer container
                ? (container, ResponseBodyKind.Json)
                : (new JValue(text), ResponseBodyKind.Text),
            _ => TryJson(text) is { } parsed
                ? (parsed, ResponseBodyKind.Json)
                : (new JValue(text), ResponseBodyKind.Text)
        };
    }

    private static Declared Declare(string? mediaType)
    {
        var type = mediaType?.ToLowerInvariant();
        if (type is null) return Declared.Unknown;
        if (type is "application/json" or "text/json" || type.EndsWith("+json")) return Declared.Json;
        if (type is "application/xml" or "text/xml" || type.EndsWith("+xml")) return Declared.Xml;
        return type.StartsWith("text/") ? Declared.Text : Declared.Unknown;
    }

    private static JToken? TryJson(string text)
    {
        try
        {
            return JsonText.Parse(text);
        }
        catch (JsonReaderException)
        {
            return null;
        }
    }

    private static JToken? TryXml(string text)
    {
        try
        {
            return XmlBodyConverter.ToJson(text);
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or JsonException)
        {
            return null;
        }
    }
}
