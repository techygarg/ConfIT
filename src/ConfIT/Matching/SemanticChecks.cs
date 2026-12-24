using System.Globalization;
using System.Text.RegularExpressions;
using ConfIT.Model;

namespace ConfIT.Matching;

/// <summary>
///     What each built-in semantic matcher accepts, and the parameters it needs. <see cref="SemanticMatcher" /> owns the
///     names, the spec syntax and the evaluation; each check here takes the response value (and the parameter written
///     in the spec) and returns the reason it fails, or null when it holds.
/// </summary>
internal static class SemanticChecks
{
    // The parameters a built-in needs, checked from the definition so a typo fails once, before the request.
    internal static string? ParameterProblem(string name, string? param) => name switch
    {
        "greaterThan" or "lessThan" when !decimal.TryParse(param, NumberStyles.Number, CultureInfo.InvariantCulture, out _)
            => $"takes a number, for example {name}(10), got '{param}'",
        "hasLength" when param is null || !param.Split(',').All(part => int.TryParse(part.Trim(), out var n) && n >= 0) || param.Split(',').Length > 2
            => $"takes a length or a min,max range, for example hasLength(3) or hasLength(1,50), got '{param}'",
        _ => null
    };

    internal static string? IsUuid(JToken value)
    {
        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";
        var s = value.Value<string>()!;
        return Regex.IsMatch(s, @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z")
            ? null
            : $"expected UUID format (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx) but got '{s}'";
    }

    internal static string? IsIsoDate(JToken value)
    {
        // ConfIT reads dates as text; a Date token only reaches here from a token built outside the library.
        if (value.Type == JTokenType.Date)
        {
            var dt = value.Value<DateTime>();
            return dt.TimeOfDay == TimeSpan.Zero
                ? null
                : "expected date-only (yyyy-MM-dd) but the value has a time component";
        }

        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";
        var s = value.Value<string>()!;
        if (DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return null;

        // A .NET service writes a date-only DateTime as midnight ("2026-05-31T00:00:00"); that is a date. The clock
        // time is judged as written, in its own offset, never converted to the machine's time zone.
        if (IsoDateTimeShape.IsMatch(s) && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
            return instant.TimeOfDay == TimeSpan.Zero
                ? null
                : "expected date-only (yyyy-MM-dd) but the value has a time component";

        return $"expected ISO date (yyyy-MM-dd) but got '{s}'";
    }

    // `\z`, not `$`: `$` also matches before a final line break, so "…Z\n" would pass.
    // yyyy-MM-ddTHH:mm, optional seconds and fraction, optional Z or offset (RFC 3339 also allows a lower-case t and z). DateTimeOffset.TryParse alone also takes
    // RFC 1123 ("Sun, 31 May 2026 10:00:00 GMT") and free forms, which are not ISO 8601.
    private static readonly Regex IsoDateTimeShape =
        new(@"^\d{4}-\d{2}-\d{2}[Tt]\d{2}:\d{2}(:\d{2}(\.\d+)?)?([Zz]|[+-]\d{2}(:?\d{2})?)?\z", RegexOptions.Compiled);

    internal static string? IsIsoDateTime(JToken value)
    {
        // ConfIT reads dates as text; a Date token only reaches here from a token built outside the library.
        if (value.Type == JTokenType.Date) return null;
        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";
        var s = value.Value<string>()!;
        if (!IsoDateTimeShape.IsMatch(s))
            return $"expected ISO datetime (yyyy-MM-ddTHH:mm:ss...) but got '{s}'";
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)
            ? null
            : $"expected ISO datetime but got '{s}'";
    }

    // contains(x) and startsWith(x) are the assertion operators with the parameter as a text operand.
    private static string? WithOperator(string operatorName, JToken value, string? param) =>
        param is null
            ? $"{operatorName} requires a parameter, for example {operatorName}(text)"
            : AssertionOperators.Evaluate(operatorName, value, new JValue(param));

    internal static string? StartsWith(JToken value, string? param) => WithOperator("startsWith", value, param);

    // The parameter is text, so an array element is matched by its text: contains(5) finds the number 5 and the
    // string "5", as oneOf does. In a string it is a substring, as the contains operator.
    internal static string? Contains(JToken value, string? param)
    {
        if (param is null || value is not JArray array) return WithOperator("contains", value, param);

        return array.Any(item => item is JValue { Type: not JTokenType.Null } && JsonText.ToInvariantString(item) == param)
            ? null
            : $"expected the array to contain {param}, actual {AssertionOperators.Show(value)}";
    }

    // oneOf(a,b,c) compares the value's text, since the parameter is text.
    internal static string? OneOf(JToken value, string? param)
    {
        if (param is null) return "oneOf requires a list, for example oneOf(done,failed)";

        var options = param.Split(',').Select(option => option.Trim()).ToList();
        return value.Type is JTokenType.Object or JTokenType.Array or JTokenType.Null || !options.Contains(JsonText.ToInvariantString(value), StringComparer.Ordinal)
            ? $"expected one of [{string.Join(", ", options)}] but got {AssertionOperators.Show(value)}"
            : null;
    }

    internal static string? IsUrl(JToken value)
    {
        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";

        var text = value.Value<string>()!;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? null
            : $"expected an absolute http or https URL but got '{text}'";
    }

    internal static string? IsBoolean(JToken value) =>
        value.Type == JTokenType.Boolean ? null : $"expected a boolean but got {value.Type}";

    internal static string? IsEmail(JToken value)
    {
        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";
        var s = value.Value<string>()!;
        return Regex.IsMatch(s, @"^[^@\s]+@[^@\s]+\.[^@\s]+\z")
            ? null
            : $"expected email format but got '{s}'";
    }

    internal static string? IsNull(JToken value) =>
        value.Type == JTokenType.Null ? null : $"expected null but got '{value}'";

    internal static string? IsNotNull(JToken value) =>
        value.Type != JTokenType.Null ? null : "expected non-null value but got null";

    internal static string? IsEmpty(JToken value) => value switch
    {
        { Type: JTokenType.String } when value.Value<string>()?.Length == 0 => null,
        { Type: JTokenType.String } s => $"expected empty string but got '{s.Value<string>()}'",
        JArray { Count: 0 }          => null,
        JArray arr                   => $"expected empty array but got array with {arr.Count} element(s)",
        JObject obj when !obj.HasValues => null,
        JObject                      => "expected empty object but got non-empty object",
        _                            => $"isEmpty requires string, array, or object but got {value.Type}"
    };

    internal static string? IsNotEmpty(JToken value) => value switch
    {
        { Type: JTokenType.String } when value.Value<string>()?.Length > 0 => null,
        { Type: JTokenType.String } => "expected non-empty string but got empty string",
        JArray { Count: > 0 }       => null,
        JArray                      => "expected non-empty array but got empty array",
        JObject obj when obj.HasValues => null,
        JObject                     => "expected non-empty object but got empty object",
        _                           => $"isNotEmpty requires string, array, or object but got {value.Type}"
    };

    internal static string? GreaterThan(JToken value, string? param) =>
        Numeric(value, param, "greaterThan", (a, t) => a > t, ">");

    internal static string? LessThan(JToken value, string? param) =>
        Numeric(value, param, "lessThan", (a, t) => a < t, "<");

    private static string? Numeric(JToken value, string? param, string matcherName,
        Func<decimal, decimal, bool> predicate, string symbol)
    {
        if (value.Type is not JTokenType.Integer and not JTokenType.Float)
            return $"{matcherName} requires a numeric field but got {value.Type}";
        if (!decimal.TryParse(param, NumberStyles.Number, CultureInfo.InvariantCulture, out var threshold))
            return $"{matcherName} parameter '{param}' is not a valid number";
        var number = JsonText.ToDouble(value);
        if (Math.Abs(number) >= (double)decimal.MaxValue)       // 1e300 and the like: outside decimal, compared as a double
            return predicate(Math.Sign(number) * decimal.MaxValue, threshold) ? null : $"expected value {symbol} {threshold} but got {JsonText.ToInvariantString(value)}";

        var actual = JsonText.ToDecimal(value);
        return predicate(actual, threshold) ? null : $"expected value {symbol} {threshold} but got {actual}";
    }

    internal static string? HasLength(JToken value, string? param)
    {
        if (param is null) return "hasLength requires a length parameter";

        var (actualLength, typeDesc) = value switch
        {
            { Type: JTokenType.String } => (value.Value<string>()?.Length ?? 0, "string"),
            JArray arr                  => (arr.Count, "array"),
            JObject obj                 => (obj.Count, "object"),
            _                           => (-1, (string?)null)
        };

        if (typeDesc is null)
            return $"hasLength requires string, array, or object but got {value.Type}";

        var parts = param.Split(',');

        if (parts.Length == 1)
        {
            if (!int.TryParse(parts[0].Trim(), out var expected))
                return $"hasLength parameter '{param}' is not a valid integer";
            return actualLength == expected
                ? null
                : $"expected {typeDesc} of length {expected} but got {actualLength}";
        }

        if (parts.Length == 2
            && int.TryParse(parts[0].Trim(), out var min)
            && int.TryParse(parts[1].Trim(), out var max))
            return actualLength >= min && actualLength <= max
                ? null
                : $"expected {typeDesc} length in [{min},{max}] (inclusive) but got {actualLength}";

        return $"hasLength parameter '{param}' must be 'n' or 'min,max'";
    }
}
