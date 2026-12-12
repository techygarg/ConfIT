using System.Text.RegularExpressions;

namespace ConfIT.Matching;

/// <summary>
///     Checks the regular expressions of <c>matcher.pattern</c> and <c>matcher.headers.pattern</c> before the request,
///     like every other mistake the definition alone can make, so a bad one fails once and naming its key instead of
///     surfacing from the comparison (and being retried).
/// </summary>
internal static class PatternRules
{
    /// <param name="patterns">Field or header name to regular expression.</param>
    /// <param name="key">The setting the patterns come from, as written in a test file, for the message.</param>
    /// <exception cref="ArgumentException">a pattern is not a valid regular expression; names the key, the field and the pattern</exception>
    internal static void Validate(IReadOnlyDictionary<string, string>? patterns, string key)
    {
        foreach (var (name, regex) in patterns ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(regex)) continue;

            if (Problem(regex) is { } problem)
                throw new ArgumentException($"{key} '{name}': '{regex}' is not a valid regular expression ({problem})");
        }
    }

    /// <returns>Null when <paramref name="regex" /> is a valid regular expression, otherwise why it is not.</returns>
    internal static string? Problem(string regex)
    {
        try
        {
            _ = new Regex(regex);
            return null;
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
    }
}
