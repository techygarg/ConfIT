using System.Net.Http;

namespace ConfIT.Runner;

/// <summary>
///     The HTTP methods a test, or a mock stub, may name. A test request and a stub's expected request share this one
///     list, so a method the library cannot send is also one it cannot stub, and both say so the same way.
/// </summary>
internal static class RequestMethod
{
    /// <summary>The supported methods as a sentence ending, for the messages that tell the author what to write.</summary>
    internal const string Supported = "GET, PUT, PATCH, POST or DELETE";

    /// <exception cref="NotSupportedException">the method is none of the supported ones</exception>
    internal static HttpMethod Parse(string method) => method.ToUpperInvariant() switch
    {
        "GET"    => HttpMethod.Get,
        "PUT"    => HttpMethod.Put,
        "PATCH"  => HttpMethod.Patch,
        "POST"   => HttpMethod.Post,
        "DELETE" => HttpMethod.Delete,
        _        => throw new NotSupportedException($"HTTP method '{method}' is not supported.")
    };
}
