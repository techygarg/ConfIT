using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using WireMock;
using WireMock.ResponseProviders;
using WireMock.Settings;

namespace ConfIT.Runner.Mock;

/// <summary>
///     Breaks the connection instead of answering. WireMock.Net 2.8.0's own fault types do not do this: they answer a
///     normal 200 (an empty body, or garbage bytes), which a service handles as a response rather than as a failed call.
///     Aborting the connection gives the service's HTTP client the failure a dependency that drops the line gives it.
///     The call is still recorded against its stub, so <c>verify</c> counts it.
/// </summary>
internal sealed class FaultResponseProvider(FaultKind kind, TimeSpan delay) : IResponseProvider
{
    private const int PromisedBodyLength = 100;
    private const string PartialBody     = "{\"isVa";

    public async Task<(IResponseMessage Message, IMapping? Mapping)> ProvideResponseAsync(
        IMapping mapping, HttpContext context, IRequestMessage requestMessage, WireMockServerSettings settings)
    {
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay);

        if (kind == FaultKind.MalformedChunk)
        {
            context.Response.StatusCode    = StatusCodes.Status200OK;
            context.Response.ContentType   = "application/json";
            context.Response.ContentLength = PromisedBodyLength;
            await context.Response.WriteAsync(PartialBody);
            await context.Response.Body.FlushAsync();
        }

        context.Abort();
        return (new ResponseMessage { StatusCode = StatusCodes.Status200OK }, mapping);
    }
}
