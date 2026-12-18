using System.IO;
using ConfIT.Matching;

namespace ConfIT.Reader;

/// <summary>
///     Rejects a test whose <c>matcher.mode</c> or <c>matcher.arrayOrder</c> is not an allowed value when its file is
///     loaded, so the author sees the key and the allowed values instead of a test that quietly compares differently.
/// </summary>
internal static class MatcherSettingsValidator
{
    /// <exception cref="InvalidDataException">a test sets an unknown value</exception>
    internal static void Validate(IEnumerable<(string Name, JToken Token)> tests, string filePath)
    {
        foreach (var (name, token) in tests)
        {
            if (token.SelectToken("api.response.matcher") is not JObject matcher) continue;

            MatchSettings.Validate(
                matcher["mode"]?.ToString(), matcher["arrayOrder"]?.ToString(),
                $"{name}.api.response.matcher", filePath);
        }
    }
}
