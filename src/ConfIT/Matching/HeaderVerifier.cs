using System.Text.RegularExpressions;
using ConfIT.Model;

namespace ConfIT.Matching;

/// <summary>
///     Compares the response headers a test lists (<c>api.response.headers</c>) and validates the ones its
///     <c>matcher.headers</c> rules name. Only listed headers are looked at: framework headers such as <c>Date</c>
///     and <c>Server</c> never fail a test that does not mention them. A header named by a pattern or semantic rule
///     is validated by that rule alone.
/// </summary>
internal static class HeaderVerifier
{
    private const string ContentType = "Content-Type";

    /// <param name="isSecret">
    ///     Whether a header's value is a secret. A failure about a secret header never quotes a value, its own or the
    ///     one expected. Null means no header is secret.
    /// </param>
    /// <returns>Every header failure, in report order; empty when nothing listed is wrong.</returns>
    internal static IReadOnlyList<string> Verify(
        IReadOnlyDictionary<string, string?>? expected,
        HeaderMatcher? rules,
        ResponseHeaders actual,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers,
        Func<string, bool>? isSecret = null)
    {
        var failures = new List<string>();
        var secret   = isSecret ?? (_ => false);
        var ruled    = new HashSet<string>(
            (rules?.Pattern?.Keys ?? Enumerable.Empty<string>()).Concat(rules?.Semantic?.Keys ?? Enumerable.Empty<string>()),
            StringComparer.OrdinalIgnoreCase);

        foreach (var (name, value) in expected ?? new Dictionary<string, string?>())
            if (!ruled.Contains(name))
                AddIfFailed(failures, CheckExact(name, value, actual, secret(name)));

        foreach (var (name, regex) in rules?.Pattern ?? new Dictionary<string, string>())
            AddIfFailed(failures, CheckPattern(name, regex, actual, secret(name)));

        foreach (var (name, spec) in rules?.Semantic ?? new Dictionary<string, string>())
            AddIfFailed(failures, CheckSemantic(name, spec, actual, customMatchers, secret(name)));

        return failures;
    }

    /// <summary>What a failure says in place of a secret value.</summary>
    internal const string NotShown = "(secret, not shown)";

    private static string Quoted(string value, bool secret) => secret ? NotShown : $"'{value}'";

    private static void AddIfFailed(List<string> failures, string? failure)
    {
        if (failure is not null)
            failures.Add(failure);
    }

    // A null expectation means the header must be absent. A Content-Type without parameters is compared by media
    // type, so `application/json` matches `application/json; charset=utf-8`; with parameters it must match in full.
    private static string? CheckExact(string name, string? expected, ResponseHeaders actual, bool secret)
    {
        var present = actual.TryGetJoined(name, out var received);

        if (expected is null)
            return present ? $"Header '{name}': expected it to be absent, but the response had {Quoted(received, secret)}" : null;

        if (!present)
            return $"Header '{name}': expected {Quoted(expected, secret)}, but the response did not carry this header";

        if (ComparesMediaType(name, expected))
            return MediaType(received).Equals(MediaType(expected), StringComparison.OrdinalIgnoreCase)
                ? null
                : $"Header '{name}': expected media type {Quoted(expected, secret)}, but the response had {Quoted(MediaType(received), secret)}";

        if (received == expected) return null;

        return secret
            ? $"Header '{name}': the value is not the expected one {NotShown}"
            : $"Header '{name}': expected '{expected}', but the response had '{received}'";
    }

    private static bool ComparesMediaType(string name, string expected) =>
        name.Equals(ContentType, StringComparison.OrdinalIgnoreCase) && !expected.Contains(';');

    private static string MediaType(string contentType) => contentType.Split(';')[0].Trim();

    private static string? CheckPattern(string name, string regex, ResponseHeaders actual, bool secret)
    {
        if (!actual.TryGetJoined(name, out var value))
            return $"Header '{name}' [pattern {regex}]: the header was missing from the response";

        return Regex.IsMatch(value, regex) ? null : $"Header '{name}' [pattern {regex}]: value {Quoted(value, secret)} does not match";
    }

    // The value is handed over as text, whatever it looks like: header values are strings, so numeric matchers
    // (greaterThan, lessThan) do not apply; matcher.assert is the tool for those.
    // A matcher's own reason usually quotes the value it judged, so for a secret header it is replaced.
    private static string? CheckSemantic(
        string name, string spec, ResponseHeaders actual,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers, bool secret)
    {
        if (!actual.TryGetJoined(name, out var value))
            return $"Header '{name}' [{spec}]: the header was missing from the response";

        var reason = SemanticMatcher.CheckValue(new JValue(value), spec, name, customMatchers);
        if (reason is null) return null;

        return secret
            ? $"Header '{name}' [{spec}]: the value {NotShown} does not satisfy it"
            : $"Header '{name}' [{spec}]: {reason}";
    }
}
