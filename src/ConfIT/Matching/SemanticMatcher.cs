using System.Globalization;
using System.Text.RegularExpressions;
using ConfIT.Reader;

namespace ConfIT.Matching;

public static class SemanticMatcher
{
    private static readonly IReadOnlyDictionary<string, SemanticMatcherFunc> BuiltIns =
        new Dictionary<string, SemanticMatcherFunc>
        {
            ["isUuid"]        = (v, _) => CheckIsUuid(v),
            ["isIsoDate"]     = (v, _) => CheckIsIsoDate(v),
            ["isIsoDateTime"] = (v, _) => CheckIsIsoDateTime(v),
            ["isEmail"]       = (v, _) => CheckIsEmail(v),
            ["isNull"]        = (v, _) => CheckIsNull(v),
            ["isNotNull"]     = (v, _) => CheckIsNotNull(v),
            ["isEmpty"]       = (v, _) => CheckIsEmpty(v),
            ["isNotEmpty"]    = (v, _) => CheckIsNotEmpty(v),
            ["greaterThan"]   = CheckGreaterThan,
            ["lessThan"]      = CheckLessThan,
            ["hasLength"]     = CheckHasLength,
            ["contains"]      = CheckContains,
            ["startsWith"]    = (v, p) => CheckWithOperator("startsWith", v, p),
            ["oneOf"]         = CheckOneOf,
            ["isUrl"]         = (v, _) => CheckIsUrl(v),
            ["isBoolean"]     = (v, _) => CheckIsBoolean(v)
        };

    /// <summary>A custom matcher may not reuse a built-in name; the bootstrapper checks this when the suite starts.</summary>
    /// <exception cref="ArgumentException">a custom matcher has a built-in matcher's name</exception>
    internal static void ValidateCustomNames(IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        foreach (var key in customMatchers?.Keys ?? Enumerable.Empty<string>())
            if (BuiltIns.ContainsKey(key))
                throw new ArgumentException($"Custom matcher '{key}' conflicts with a built-in matcher name");
    }

    public static void ValidateSpecs(
        Dictionary<string, string>? semantic,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        if (semantic is not { Count: > 0 }) return;

        ValidateCustomNames(customMatchers);

        foreach (var (fieldPath, spec) in semantic)
        {
            var (name, param) = ParseSpec(spec, fieldPath);
            if (!BuiltIns.ContainsKey(name) && (customMatchers == null || !customMatchers.ContainsKey(name)))
                throw new ArgumentException(
                    $"Unknown semantic matcher '{name}' for field '{fieldPath}'. Built-in (names are case-sensitive): " +
                    $"{string.Join(", ", BuiltIns.Keys)}" +
                    (customMatchers is { Count: > 0 } ? $"; custom: {string.Join(", ", customMatchers.Keys)}" : string.Empty));

            ValidatePath(fieldPath);
            if (ParameterProblem(name, param) is { } problem)
                throw new ArgumentException($"Semantic matcher '{spec}' for field '{fieldPath}': {problem}");
        }
    }

    // A semantic path addresses one value: no `*` segment (ignore and pattern take that), and valid JSONPath syntax.
    private static void ValidatePath(string fieldPath)
    {
        if (fieldPath.Split("__").Contains("*"))
            throw new ArgumentException(
                $"matcher.semantic path '{fieldPath}' has a '*' segment; a semantic matcher judges one value (address an " +
                "element as items[0]). '*' works in ignore and pattern.");
        try
        {
            _ = new JObject().SelectTokens(fieldPath.Replace("__", ".")).ToList();
        }
        catch (Newtonsoft.Json.JsonException exception)
        {
            throw new ArgumentException($"matcher.semantic path '{fieldPath}' is not a valid path ({exception.Message})");
        }
    }

    // The parameters a built-in needs, checked from the definition so a typo fails once, before the request.
    private static string? ParameterProblem(string name, string? param) => name switch
    {
        "greaterThan" or "lessThan" when !decimal.TryParse(param, NumberStyles.Number, CultureInfo.InvariantCulture, out _)
            => $"takes a number, for example {name}(10), got '{param}'",
        "hasLength" when param is null || !param.Split(',').All(part => int.TryParse(part.Trim(), out var n) && n >= 0) || param.Split(',').Length > 2
            => $"takes a length or a min,max range, for example hasLength(3) or hasLength(1,50), got '{param}'",
        _ => null
    };

    /// <summary>One semantic matcher that did not hold; <see cref="FieldAbsent" /> when the response lacked the field.</summary>
    internal readonly record struct SemanticFailure(string Message, bool FieldAbsent);

    // Returns null on success, or a failure description on the first failing field. Throws when the field is
    // absent from the response. Mutates actual and expected by removing the evaluated fields (so the diff step
    // skips them). The verification path uses Evaluate, which reports every failure and never throws for this.
    public static string? Apply(
        JToken actual,
        JToken? expected,
        Dictionary<string, string>? semantic,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        var failures = Evaluate(actual, expected, semantic, customMatchers);
        if (failures.Count == 0) return null;

        return failures[0].FieldAbsent
            ? throw new InvalidOperationException(failures[0].Message)
            : failures[0].Message;
    }

    // Every spec is evaluated, in definition order. Each evaluated field is removed from both tokens, whether it
    // held or not, so the structural diff that follows never reports it a second time. expected may be null when a
    // test defines semantic matchers but omits response.body.
    internal static IReadOnlyList<SemanticFailure> Evaluate(
        JToken actual,
        JToken? expected,
        Dictionary<string, string>? semantic,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        var failures = new List<SemanticFailure>();
        if (semantic is not { Count: > 0 }) return failures;

        foreach (var (fieldPath, matcherSpec) in semantic)
        {
            var (name, param) = ParseSpec(matcherSpec, fieldPath);
            var matcher       = Lookup(name, fieldPath, customMatchers);

            var jPath       = fieldPath.Replace("__", ".");
            var actualField = actual.SelectToken(jPath);

            if (actualField is null)
                failures.Add(new SemanticFailure(
                    $"Semantic matcher '{matcherSpec}': field '{fieldPath}' was absent from the response", true));
            else if (matcher(actualField, param) is { } reason)
                failures.Add(new SemanticFailure($"field '{fieldPath}' [{matcherSpec}]: {reason}", false));

            Claim(actualField);
            Claim(expected?.SelectToken(jPath));
        }

        return failures;
    }

    // A field leaves the diff with its property. An array element cannot be removed that way (its parent is the
    // array, which a property cannot lose), and removing it would shift the indices a later path such as items[1]
    // addresses, so it is replaced with null on both sides instead: the diff sees the same value twice. Shared with
    // matcher.assert, whose judged values leave the diff the same way.
    internal static void Claim(JToken? field)
    {
        switch (field?.Parent)
        {
            case JArray:
                field.Replace(JValue.CreateNull());
                break;
            case JProperty property:
                property.Remove();
                break;
        }
    }

    /// <returns>The failure reason, or null when the value satisfies the matcher.</returns>
    internal static string? CheckValue(
        JToken value,
        string matcherSpec,
        string fieldName,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        var (name, param) = ParseSpec(matcherSpec, fieldName);
        return Lookup(name, fieldName, customMatchers)(value, param);
    }

    private static SemanticMatcherFunc Lookup(
        string name, string fieldPath, IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        if (BuiltIns.TryGetValue(name, out var builtIn)) return builtIn;
        if (customMatchers != null && customMatchers.TryGetValue(name, out var custom)) return custom;

        throw new ArgumentException($"Unknown semantic matcher '{name}' for field '{fieldPath}'");
    }

    private static (string name, string? param) ParseSpec(string spec, string fieldPath)
    {
        var parenIdx = spec.IndexOf('(');
        if (parenIdx == -1)
            return (spec, null);

        if (!spec.EndsWith(')'))
            throw new ArgumentException(
                $"Malformed matcher spec '{spec}' for field '{fieldPath}': missing closing parenthesis");

        return (spec[..parenIdx], spec[(parenIdx + 1)..^1]);
    }

    private static string? CheckIsUuid(JToken value)
    {
        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";
        var s = value.Value<string>()!;
        return Regex.IsMatch(s, @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z")
            ? null
            : $"expected UUID format (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx) but got '{s}'";
    }

    private static string? CheckIsIsoDate(JToken value)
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

    private static string? CheckIsIsoDateTime(JToken value)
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
    private static string? CheckWithOperator(string operatorName, JToken value, string? param) =>
        param is null
            ? $"{operatorName} requires a parameter, for example {operatorName}(text)"
            : AssertionOperators.Evaluate(operatorName, value, new JValue(param));

    // The parameter is text, so an array element is matched by its text: contains(5) finds the number 5 and the
    // string "5", as oneOf does. In a string it is a substring, as the contains operator.
    private static string? CheckContains(JToken value, string? param)
    {
        if (param is null || value is not JArray array) return CheckWithOperator("contains", value, param);

        return array.Any(item => item is JValue { Type: not JTokenType.Null } && JsonText.ToInvariantString(item) == param)
            ? null
            : $"expected the array to contain {param}, actual {AssertionOperators.Show(value)}";
    }

    // oneOf(a,b,c) compares the value's text, since the parameter is text.
    private static string? CheckOneOf(JToken value, string? param)
    {
        if (param is null) return "oneOf requires a list, for example oneOf(done,failed)";

        var options = param.Split(',').Select(option => option.Trim()).ToList();
        return value.Type is JTokenType.Object or JTokenType.Array or JTokenType.Null || !options.Contains(JsonText.ToInvariantString(value), StringComparer.Ordinal)
            ? $"expected one of [{string.Join(", ", options)}] but got {AssertionOperators.Show(value)}"
            : null;
    }

    private static string? CheckIsUrl(JToken value)
    {
        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";

        var text = value.Value<string>()!;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? null
            : $"expected an absolute http or https URL but got '{text}'";
    }

    private static string? CheckIsBoolean(JToken value) =>
        value.Type == JTokenType.Boolean ? null : $"expected a boolean but got {value.Type}";

    private static string? CheckIsEmail(JToken value)
    {
        if (value.Type != JTokenType.String)
            return $"expected a string but got {value.Type}";
        var s = value.Value<string>()!;
        return Regex.IsMatch(s, @"^[^@\s]+@[^@\s]+\.[^@\s]+\z")
            ? null
            : $"expected email format but got '{s}'";
    }

    private static string? CheckIsNull(JToken value) =>
        value.Type == JTokenType.Null ? null : $"expected null but got '{value}'";

    private static string? CheckIsNotNull(JToken value) =>
        value.Type != JTokenType.Null ? null : "expected non-null value but got null";

    private static string? CheckIsEmpty(JToken value) => value switch
    {
        { Type: JTokenType.String } when value.Value<string>()?.Length == 0 => null,
        { Type: JTokenType.String } s => $"expected empty string but got '{s.Value<string>()}'",
        JArray { Count: 0 }          => null,
        JArray arr                   => $"expected empty array but got array with {arr.Count} element(s)",
        JObject obj when !obj.HasValues => null,
        JObject                      => "expected empty object but got non-empty object",
        _                            => $"isEmpty requires string, array, or object but got {value.Type}"
    };

    private static string? CheckIsNotEmpty(JToken value) => value switch
    {
        { Type: JTokenType.String } when value.Value<string>()?.Length > 0 => null,
        { Type: JTokenType.String } => "expected non-empty string but got empty string",
        JArray { Count: > 0 }       => null,
        JArray                      => "expected non-empty array but got empty array",
        JObject obj when obj.HasValues => null,
        JObject                     => "expected non-empty object but got empty object",
        _                           => $"isNotEmpty requires string, array, or object but got {value.Type}"
    };

    private static string? CheckGreaterThan(JToken value, string? param) =>
        CheckNumeric(value, param, "greaterThan", (a, t) => a > t, ">");

    private static string? CheckLessThan(JToken value, string? param) =>
        CheckNumeric(value, param, "lessThan", (a, t) => a < t, "<");

    private static string? CheckNumeric(JToken value, string? param, string matcherName,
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

    private static string? CheckHasLength(JToken value, string? param)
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
