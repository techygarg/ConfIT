using System.IO;
using System.Net;
using ConfIT.Model;

namespace ConfIT.Runner.Mock;

/// <summary>
///     One registered interaction, as the failure messages need to name it: <see cref="Id" /> is how a logged call is
///     attributed to it, <see cref="Description" /> says what it matches (<c>GET /api/demo</c>).
/// </summary>
internal sealed record MockStub(Guid Id, string Description, CallVerification? Verify)
{
    // The query a stub's path carries and its `params`, as one query: GET /api/demo?a=1&b=2.
    internal static string Describe(HttpTestRequest request)
    {
        var queryStart = request.Path.IndexOf('?');
        var path       = queryStart < 0 ? request.Path : request.Path[..queryStart];
        var parts      = new List<string>();
        if (queryStart >= 0 && queryStart < request.Path.Length - 1) parts.Add(request.Path[(queryStart + 1)..]);
        if (request.Params is { Count: > 0 })
            parts.AddRange(request.Params.Select(param => $"{param.Key.Trim()}={param.Value.Trim()}"));

        var query = parts.Count > 0 ? "?" + string.Join('&', parts) : string.Empty;
        return $"{request.Method.ToUpperInvariant()} {path}{query}";
    }

    /// <summary>
    ///     The stub's path without its query, and the params to match. WireMock matches a path without its query, so a
    ///     query written in the path (as <c>api.request.path</c> allows) is matched as params, decoded the way WireMock
    ///     decodes the call's (<c>+</c> is a space); a key also in <c>params</c> takes the <c>params</c> value.
    /// </summary>
    /// <exception cref="InvalidDataException">the query repeats a key: a stub matches one value per parameter</exception>
    internal static (string Path, Dictionary<string, string> Params) PathAndParams(HttpTestRequest request, string label)
    {
        var parameters = new Dictionary<string, string>();
        var queryStart = request.Path.IndexOf('?');
        var path       = request.Path;
        if (queryStart >= 0)
        {
            path = request.Path[..queryStart];
            foreach (var pair in request.Path[(queryStart + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = pair.IndexOf('=');
                var key       = WebUtility.UrlDecode(separator < 0 ? pair : pair[..separator]);
                var value     = separator < 0 ? string.Empty : WebUtility.UrlDecode(pair[(separator + 1)..]);
                if (!parameters.TryAdd(key, value))
                    throw new InvalidDataException(
                        $"{label}: the path's query repeats '{key}'; a stub matches one value per parameter");
            }
        }

        foreach (var (key, value) in request.Params ?? new Dictionary<string, string>())
            parameters[key] = value;

        return (path, parameters);
    }
}
