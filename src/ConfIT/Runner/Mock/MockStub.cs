using ConfIT.Model;

namespace ConfIT.Runner.Mock;

/// <summary>
///     One registered interaction, as the failure messages need to name it: <see cref="Id" /> is how a logged call is
///     attributed to it, <see cref="Description" /> says what it matches (<c>GET /api/demo</c>).
/// </summary>
internal sealed record MockStub(Guid Id, string Description, CallVerification? Verify)
{
    internal static string Describe(HttpTestRequest request)
    {
        var query = request.Params is { Count: > 0 }
            ? "?" + string.Join('&', request.Params.Select(param => $"{param.Key.Trim()}={param.Value.Trim()}"))
            : string.Empty;

        return $"{request.Method.ToUpperInvariant()} {request.Path}{query}";
    }
}
