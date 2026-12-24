using ConfIT.Model;

namespace ConfIT.Matching;

public static class SemanticMatcher
{
    // Keep every entry in the indexer form, name in brackets and then an equals sign: tools/check-testcases.py finds the
    // built-in matcher names by it, though the checks themselves are in SemanticChecks. Do not write a quoted name in that
    // form anywhere else in this file, or it reads as a matcher.
    private static readonly IReadOnlyDictionary<string, SemanticMatcherFunc> BuiltIns =
        new Dictionary<string, SemanticMatcherFunc>
        {
            ["isUuid"]        = (v, _) => SemanticChecks.IsUuid(v),
            ["isIsoDate"]     = (v, _) => SemanticChecks.IsIsoDate(v),
            ["isIsoDateTime"] = (v, _) => SemanticChecks.IsIsoDateTime(v),
            ["isEmail"]       = (v, _) => SemanticChecks.IsEmail(v),
            ["isNull"]        = (v, _) => SemanticChecks.IsNull(v),
            ["isNotNull"]     = (v, _) => SemanticChecks.IsNotNull(v),
            ["isEmpty"]       = (v, _) => SemanticChecks.IsEmpty(v),
            ["isNotEmpty"]    = (v, _) => SemanticChecks.IsNotEmpty(v),
            ["greaterThan"]   = SemanticChecks.GreaterThan,
            ["lessThan"]      = SemanticChecks.LessThan,
            ["hasLength"]     = SemanticChecks.HasLength,
            ["contains"]      = SemanticChecks.Contains,
            ["startsWith"]    = SemanticChecks.StartsWith,
            ["oneOf"]         = SemanticChecks.OneOf,
            ["isUrl"]         = (v, _) => SemanticChecks.IsUrl(v),
            ["isBoolean"]     = (v, _) => SemanticChecks.IsBoolean(v)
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
            if (SemanticChecks.ParameterProblem(name, param) is { } problem)
                throw new ArgumentException($"Semantic matcher '{spec}' for field '{fieldPath}': {problem}");
        }
    }

    // A semantic path addresses one value: no `*` segment (ignore and pattern take that), and valid JSONPath syntax.
    private static void ValidatePath(string fieldPath)
    {
        if (FieldPath.HasWildcard(fieldPath))
            throw new ArgumentException(
                $"matcher.semantic path '{fieldPath}' has a '*' segment; a semantic matcher judges one value (address an " +
                "element as items[0]). '*' works in ignore and pattern.");
        if (JsonText.PathProblem(FieldPath.ToJsonPath(fieldPath)) is { } problem)
            throw new ArgumentException($"matcher.semantic path '{fieldPath}' is not a valid path ({problem})");
    }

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

            var jPath       = FieldPath.ToJsonPath(fieldPath);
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
}
