using System.IO;
using ConfIT.Model;

namespace ConfIT.Matching;

/// <summary>
///     How a response body is compared: whether fields the expectation does not mention are ignored (<c>subset</c>)
///     and whether arrays are matched as multisets (<c>any</c>). The defaults, <c>strict</c> and <c>ordered</c>, are
///     whole-body equality with arrays compared by position. The allowed values are declared as the dictionaries
///     below, which <c>tools/check-testcases.py</c> reads.
/// </summary>
internal readonly record struct MatchSettings(bool Subset, bool AnyOrder)
{
    private static readonly Dictionary<string, bool> Modes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["strict"] = false,
        ["subset"] = true
    };

    private static readonly Dictionary<string, bool> ArrayOrders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ordered"] = false,
        ["any"]     = true
    };

    internal bool IsDefault => !Subset && !AnyOrder;

    /// <exception cref="InvalidDataException">a value outside the allowed set, naming the key and the allowed values</exception>
    internal static MatchSettings From(Matcher? matcher) =>
        Parse(matcher?.Mode, matcher?.ArrayOrder, "matcher.mode", "matcher.arrayOrder", null);

    /// <summary>Checks a pair of values read from a file; the message names <paramref name="keyPrefix" /> and the file.</summary>
    internal static void Validate(string? mode, string? arrayOrder, string keyPrefix, string filePath) =>
        Parse(mode, arrayOrder, $"{keyPrefix}.mode", $"{keyPrefix}.arrayOrder", filePath);

    private static MatchSettings Parse(string? mode, string? arrayOrder, string modeKey, string arrayOrderKey, string? filePath) =>
        new(Lookup(Modes, mode, modeKey, filePath), Lookup(ArrayOrders, arrayOrder, arrayOrderKey, filePath));

    private static bool Lookup(Dictionary<string, bool> allowed, string? value, string key, string? filePath)
    {
        if (value is null) return false;
        if (allowed.TryGetValue(value.Trim(), out var flag)) return flag;

        throw new InvalidDataException(
            $"'{key}' must be one of [{string.Join(", ", allowed.Keys)}]{(filePath is null ? string.Empty : $" in {filePath}")}. Got: '{value}'");
    }
}
