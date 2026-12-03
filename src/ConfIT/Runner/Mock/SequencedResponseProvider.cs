using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using WireMock;
using WireMock.ResponseProviders;
using WireMock.Settings;

namespace ConfIT.Runner.Mock;

/// <summary>
///     Serves one response per call, in order, and the last one for every call after the list is used up. The counter
///     lives in this object, which is created for each test by <see cref="HttpMockServer.Initialize" />, so a sequence
///     always starts at its first entry and two interactions never share a position.
/// </summary>
internal sealed class SequencedResponseProvider : IResponseProvider
{
    private readonly IReadOnlyList<IResponseProvider> _responses;
    private int _calls;

    internal SequencedResponseProvider(IReadOnlyList<IResponseProvider> responses)
    {
        if (responses.Count == 0)
            throw new ArgumentException("A sequence needs at least one response.", nameof(responses));

        _responses = responses;
    }

    public Task<(IResponseMessage Message, IMapping? Mapping)> ProvideResponseAsync(
        IMapping mapping, HttpContext context, IRequestMessage requestMessage, WireMockServerSettings settings)
    {
        var position = Math.Min(Interlocked.Increment(ref _calls), _responses.Count) - 1;
        return _responses[position].ProvideResponseAsync(mapping, context, requestMessage, settings);
    }
}
