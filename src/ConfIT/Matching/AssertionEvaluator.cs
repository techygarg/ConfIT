using ConfIT.Model;
using Newtonsoft.Json;

namespace ConfIT.Matching;

/// <summary>
///     Checks <c>matcher.assert</c> entries: <see cref="Validate" /> finds a malformed entry from the definition alone,
///     before the request is sent, and <see cref="Evaluate" /> runs the entries against the response document. An entry
///     selects values with a JSONPath; without <c>each</c> it must select exactly one, with <c>each</c> every selected
///     value must satisfy every operator and selecting none passes.
/// </summary>
internal static class AssertionEvaluator
{
    private const string Exists = "exists";
    private const string BodyPrefix = "$.body";

    #region Definition errors

    /// <exception cref="ArgumentException">an entry with no path or no operator, an unknown operator, or an unusable operand</exception>
    internal static void Validate(IEnumerable<AssertRule>? rules)
    {
        foreach (var rule in rules ?? Enumerable.Empty<AssertRule>())
        {
            if (string.IsNullOrWhiteSpace(rule.Path) || !rule.Path.StartsWith('$'))
                throw new ArgumentException(
                    $"matcher.assert needs a 'path' that starts with $ (for example $.body.id), got '{rule.Path}'");

            ValidatePathSyntax(rule.Path);

            if (rule.Operators.Count == 0)
                throw new ArgumentException(
                    $"matcher.assert path '{rule.Path}' has no operator. Valid operators: {OperatorList()}");

            foreach (var (name, operand) in rule.Operators)
            {
                if (!AssertionOperators.IsOperator(name))
                    throw new ArgumentException(
                        $"Unknown assertion operator '{name}' in matcher.assert for path '{rule.Path}'. " +
                        $"Valid operators: {OperatorList()}. Use 'each: true' when the path selects several values.");

                if (AssertionOperators.ValidateOperand(name, operand) is { } problem)
                    throw new ArgumentException($"matcher.assert path '{rule.Path}': operator '{name}' {problem}, got {AssertionOperators.Show(operand)}");
            }
        }
    }

    private static void ValidatePathSyntax(string path)
    {
        try
        {
            _ = new JObject().SelectTokens(path).ToList();
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"matcher.assert path '{path}' is not a valid JSONPath: {exception.Message}");
        }
    }

    private static string OperatorList() => string.Join(", ", AssertionOperators.Names);

    #endregion

    #region Evaluation

    /// <returns>One failure per violated operator (per selected value under <c>each</c>), in entry order.</returns>
    /// <exception cref="InvalidOperationException">
    ///     a path selects several values and the entry does not say <c>each</c>; marked with <see cref="DefinitionError" />,
    ///     so a retried test stops at once
    /// </exception>
    /// <param name="isSecretHeader">
    ///     Whether a header's value is a secret: a failure about a value under <c>$.headers</c> never quotes it, nor the
    ///     operand it was compared with. Null means no header is secret.
    /// </param>
    internal static IReadOnlyList<string> Evaluate(
        IEnumerable<AssertRule>? rules, JObject document, Func<string, bool>? isSecretHeader = null)
    {
        var failures = new List<string>();
        foreach (var rule in rules ?? Enumerable.Empty<AssertRule>())
            EvaluateRule(rule, document, failures, isSecretHeader ?? (_ => false));

        return failures;
    }

    private static void EvaluateRule(AssertRule rule, JObject document, List<string> failures, Func<string, bool> isSecretHeader)
    {
        var selected = document.SelectTokens(rule.Path).ToList();

        if (selected.Count > 1 && !rule.Each && rule.Operators.Keys.Any(name => name != Exists))
            throw DefinitionError.Mark(new InvalidOperationException(
                $"matcher.assert path '{rule.Path}' selected {selected.Count} values; add 'each: true' to require every one to satisfy the operators"));

        foreach (var (name, operand) in rule.Operators)
            if (name == Exists)
                CheckExists(rule, operand, selected, failures, isSecretHeader);
            else
                CheckOperator(rule, name, operand, selected, failures, isSecretHeader);
    }

    private static void CheckOperator(
        AssertRule rule, string name, JToken operand, List<JToken> selected, List<string> failures,
        Func<string, bool> isSecretHeader)
    {
        if (selected.Count == 0)
        {
            if (!rule.Each)
                failures.Add($"Assert {rule.Path} {name} {AssertionOperators.Show(operand)}: the path selected no value");
            return;
        }

        foreach (var value in selected)
            if (AssertionOperators.Evaluate(name, value, operand) is { } reason)
                failures.Add(Describe(rule, name, operand, reason, value, isSecretHeader));
    }

    private static void CheckExists(
        AssertRule rule, JToken operand, List<JToken> selected, List<string> failures, Func<string, bool> isSecretHeader)
    {
        var expectPresent = operand.Value<bool>();
        if (expectPresent && selected.Count == 0)
            failures.Add($"Assert {rule.Path} exists: the path selected no value");
        else if (!expectPresent && selected.Count > 0)
            failures.Add($"Assert {rule.Path} exists false: expected no value, actual {Shown(selected[0], isSecretHeader)}");
    }

    // The operand is hidden too: a test can inject a secret into what it expects (`"Bearer {{token}}"`).
    private static string Describe(
        AssertRule rule, string name, JToken operand, string reason, JToken value, Func<string, bool> isSecretHeader)
    {
        var location = rule.Each ? $" (at {LocationOf(value)})" : string.Empty;

        if (SecretHeaderAt(value, isSecretHeader) is { } header)
            return $"Assert {rule.Path} {name} {HeaderVerifier.NotShown}{location}: the value of header '{header}' does not satisfy it";
        if (SecretHeaderHeldBy(value, isSecretHeader) is { } held)
            return $"Assert {rule.Path} {name} {HeaderVerifier.NotShown}{location}: the value holds header '{held}', which is secret, and does not satisfy it";

        return $"Assert {rule.Path} {name} {AssertionOperators.Show(operand)}{location}: {reason}";
    }

    private static string Shown(JToken value, Func<string, bool> isSecretHeader) =>
        SecretHeaderAt(value, isSecretHeader) is null && SecretHeaderHeldBy(value, isSecretHeader) is null
            ? AssertionOperators.Show(value)
            : HeaderVerifier.NotShown;

    // The header a selected value belongs to, when it sits under `headers` of the response document itself (not under a
    // body field that happens to be called `headers`) and that header is secret.
    private static string? SecretHeaderAt(JToken value, Func<string, bool> isSecretHeader)
    {
        for (JToken? current = value; current is not null; current = current.Parent)
            if (current.Parent is JProperty { Parent: JObject headers } property
                && IsDocumentHeaders(headers)
                && isSecretHeader(property.Name))
                return property.Name;

        return null;
    }

    // A secret header inside a selected value that contains the headers: the response document's headers object, or
    // the document itself (`$`). Showing either would quote the secret.
    private static string? SecretHeaderHeldBy(JToken value, Func<string, bool> isSecretHeader)
    {
        var headers = value switch
        {
            JObject { Parent: null } document when document["headers"] is JObject own && IsDocumentHeaders(own) => own,
            JObject own when IsDocumentHeaders(own) => own,
            _ => null
        };

        return headers?.Properties().Select(header => header.Name).FirstOrDefault(isSecretHeader);
    }

    private static bool IsDocumentHeaders(JObject headers) =>
        headers.Parent is JProperty { Name: "headers", Parent: JObject { Parent: null } };

    private static string LocationOf(JToken value) => string.IsNullOrEmpty(value.Path) ? "$" : $"$.{value.Path}";

    #endregion

    #region Claiming

    /// <returns>
    ///     JSONPaths, relative to the body, of the body values the entries select. Matching removes them from the exact
    ///     comparison so a value an assertion judges is not judged again. <c>$.body</c> on its own claims nothing.
    /// </returns>
    internal static IEnumerable<string> BodyPaths(IEnumerable<AssertRule>? rules) =>
        (rules ?? Enumerable.Empty<AssertRule>())
            .Select(rule => rule.Path)
            .Where(path => IsBodyPath(path) && path.Length > BodyPrefix.Length)
            .Select(path => "$" + path[BodyPrefix.Length..]);

    /// <summary>The path addresses the body (<c>$.body</c> or below it), not <c>$.bodyText</c>, the status or a header.</summary>
    internal static bool IsBodyPath(string path) =>
        path.StartsWith(BodyPrefix, StringComparison.Ordinal)
        && (path.Length == BodyPrefix.Length || path[BodyPrefix.Length] is '.' or '[');

    #endregion
}
