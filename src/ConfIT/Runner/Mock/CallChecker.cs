using System.IO;
using ConfIT.Model;
using Newtonsoft.Json;
using WireMock.Logging;
using WireMock;
using WireMock.Matchers;

namespace ConfIT.Runner.Mock;

/// <summary>
///     The rules and the wording of <c>verify</c>: what a definition may ask for, which logged calls a <c>verify</c>
///     counts, and the failure text for a wrong count or an unmatched request. <see cref="MockCallVerifier" /> decides
///     when the log can be trusted.
/// </summary>
internal static class CallChecker
{
    #region Definition

    /// <exception cref="InvalidDataException">the verification asks for nothing, or for something impossible</exception>
    internal static void Validate(CallVerification verify, string where)
    {
        if (verify.Count is null && verify.Min is null && verify.Max is null)
            throw new InvalidDataException($"{where}: verify needs 'count', or 'min' and/or 'max'");
        if (verify.Count is not null && (verify.Min is not null || verify.Max is not null))
            throw new InvalidDataException($"{where}: verify 'count' cannot be combined with 'min' or 'max'");

        foreach (var (key, value) in new[] { ("count", verify.Count), ("min", verify.Min), ("max", verify.Max) })
            if (value < 0)
                throw new InvalidDataException($"{where}: verify.{key} must be 0 or more, got {value}");

        if (verify.Min > verify.Max)
            throw new InvalidDataException($"{where}: verify.min ({verify.Min}) is larger than verify.max ({verify.Max})");
    }

    #endregion

    #region Counting

    /// <summary>Whether a call that matched the stub also carries the body and headers the verification narrows to.</summary>
    internal static bool IsCounted(CallVerification verify, ILogEntry entry) =>
        BodyMatches(verify.Body, entry.RequestMessage!) && HeadersMatch(verify.Headers, entry.RequestMessage!);   // WireMock logs every entry with the request it received

    private static bool BodyMatches(JToken? body, IRequestMessage request)
    {
        if (body is null || body.Type == JTokenType.Null) return true;

        var actual = request.BodyData?.BodyAsJson;
        return actual is not null && BuilderExtension.JsonBodyMatcher(body).IsMatch(actual).IsPerfect();
    }

    private static bool HeadersMatch(Dictionary<string, string>? expected, IRequestMessage request) =>
        expected is not { Count: > 0 } ||
        expected.All(header => request.Headers is not null && request.Headers.Any(actual =>
            string.Equals(actual.Key, header.Key.Trim(), StringComparison.OrdinalIgnoreCase) &&
            actual.Value.Any(value => string.Equals(value.Trim(), header.Value.Trim(), StringComparison.Ordinal))));

    #endregion

    #region Failure text

    /// <returns>Null when <paramref name="actual" /> satisfies the stub's verification.</returns>
    internal static string? CountFailure(MockStub stub, int actual)
    {
        var verify = stub.Verify!;
        var (satisfied, expectation) = verify switch
        {
            { Count: { } count }            => (actual == count, count == 0 ? "no calls" : Calls(count)),
            { Min: { } min, Max: { } max }  => (actual >= min && actual <= max, $"{min} to {max} calls"),
            { Min: { } min }                => (actual >= min, $"at least {Calls(min)}"),
            { Max: { } max }                => (actual <= max, $"at most {Calls(max)}"),
            _                               => (true, string.Empty)
        };

        return satisfied
            ? null
            : $"Mock call count for {stub.Description}: expected {expectation}{Restriction(verify)}, got {actual}";
    }

    private static string Calls(int number) => number == 1 ? "1 call" : $"{number} calls";

    private static string Restriction(CallVerification verify)
    {
        var parts = new List<string>();
        if (verify.Body is { } body && body.Type != JTokenType.Null)
            parts.Add($"body {body.ToString(Formatting.None)}");
        if (verify.Headers is { Count: > 0 } headers)
            parts.Add("header " + string.Join(", ", headers.Select(header => $"{header.Key.Trim()}: {header.Value.Trim()}")));

        return parts.Count == 0 ? string.Empty : $" matching {string.Join(" and ", parts)}";
    }

    /// <summary>One failure per distinct unmatched request, with how many times it was made and the closest stub.</summary>
    internal static IReadOnlyList<string> UnmatchedFailures(IEnumerable<ILogEntry> unmatched, IReadOnlyList<MockStub> stubs) =>
        unmatched
            .GroupBy(entry => Describe(entry.RequestMessage!))   // as above: a logged entry always has its request
            .Select(group =>
            {
                var calls = group.Count();
                return $"Unmatched outbound request{(calls > 1 ? $" ({calls} calls)" : string.Empty)}: " +
                       $"{group.Key} — {Closest(group.First(), stubs)}";
            })
            .ToList();

    private static string Describe(IRequestMessage request)
    {
        var query = request.RawQuery?.TrimStart('?');
        return $"{request.Method.ToUpperInvariant()} {request.Path}{(string.IsNullOrEmpty(query) ? string.Empty : "?" + query)}";
    }

    private static string Closest(ILogEntry entry, IReadOnlyList<MockStub> stubs)
    {
        if (stubs.Count == 0) return "no stubs are registered";

        var closest = stubs.FirstOrDefault(stub => stub.Id == entry.PartialMappingGuid);
        return closest is null ? "no stub came close" : $"closest stub: {closest.Description}";
    }

    #endregion
}
