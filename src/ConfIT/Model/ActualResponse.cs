using System.Net.Http;

namespace ConfIT.Model;

/// <summary>The parts of a service's answer that are verified, or addressed by <c>extract</c>.</summary>
internal sealed record ActualResponse(int StatusCode, JToken Body, ResponseHeaders Headers, string BodyText)
{
    /// <param name="response">What the service sent: its status code and headers.</param>
    /// <param name="body">The body as <c>ResponseBodyReader</c> produced it, which also supplies the raw text.</param>
    internal static ActualResponse From(HttpResponseMessage response, JToken body) =>
        new((int)response.StatusCode, body, ResponseHeaders.From(response), ResponseBodyInfo.TextOf(body));
}
