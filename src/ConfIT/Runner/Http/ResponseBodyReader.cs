using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using ConfIT.Model;
using Newtonsoft.Json;

namespace ConfIT.Runner.Http;

/// <summary>
///     Reads a response body into the <see cref="JToken" /> the rest of the pipeline works with, annotated with
///     how it was read (<see cref="ResponseBodyInfo" />): an empty or whitespace-only body is JSON null, and a
///     body that is not JSON is its raw text as a string. Reading never throws on content — not even for a
///     <c>charset</c> .NET does not know, which is read as UTF-8 — so the status code is always checked before
///     the body is looked at.
/// </summary>
internal static class ResponseBodyReader
{
    internal static async Task<JToken> Read(HttpResponseMessage response)
    {
        var text         = await ReadText(response.Content);
        var contentType  = response.Content.Headers.ContentType?.ToString();
        var (body, kind) = Parse(text);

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

    private static (JToken Body, ResponseBodyKind Kind) Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return (JValue.CreateNull(), ResponseBodyKind.Empty);

        try
        {
            return (JToken.Parse(text), ResponseBodyKind.Json);
        }
        catch (JsonReaderException)
        {
            return (new JValue(text), ResponseBodyKind.NotJson);
        }
    }
}
