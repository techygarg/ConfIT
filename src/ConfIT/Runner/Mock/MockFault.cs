using System.IO;

namespace ConfIT.Runner.Mock;

internal enum FaultKind
{
    /// <summary>The connection is dropped before any byte of a response is sent.</summary>
    EmptyResponse,

    /// <summary>The status line and headers go out, a few bytes of the body follow, and the connection is dropped.</summary>
    MalformedChunk
}

/// <summary>
///     The faults a mock response can have. A fault is a connection-level failure for the service under test: neither
///     answers with a status. A connection <em>reset</em> is not offered. The names are the dictionary keys below, which
///     <c>tools/check-testcases.py</c> reads, so a name added here is never rejected there.
/// </summary>
internal static class MockFault
{
    internal static readonly IReadOnlyDictionary<string, FaultKind> Kinds =
        new Dictionary<string, FaultKind>(StringComparer.OrdinalIgnoreCase)
        {
            ["emptyResponse"]  = FaultKind.EmptyResponse,
            ["malformedChunk"] = FaultKind.MalformedChunk
        };

    /// <exception cref="InvalidDataException">the name is not a supported fault</exception>
    internal static FaultKind Parse(string name, string where) =>
        Kinds.TryGetValue(name.Trim(), out var kind)
            ? kind
            : throw new InvalidDataException(
                $"{where}: fault '{name}' is not supported; use {string.Join(" or ", Kinds.Keys)} (a connection reset is not offered)");
}
