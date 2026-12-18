using System.Globalization;
using System.Text.RegularExpressions;
using ConfIT.Reader;
using Newtonsoft.Json;

namespace ConfIT.Matching;

/// <summary>
///     The operators of a <c>matcher.assert</c> entry, and the checks the matching semantic matchers
///     (<c>contains</c>, <c>startsWith</c>) share with them. A check returns null when the value satisfies the operator
///     and the reason otherwise; a value of the wrong type is a failure that names its type, never an exception.
///     The vocabulary is the dictionary below, which <c>tools/check-testcases.py</c> reads.
/// </summary>
internal static class AssertionOperators
{
    private delegate string? Check(JToken actual, JToken operand);

    private static readonly Dictionary<string, Check> Operators = new()
    {
        ["exists"]     = (_, _) => null,                    // the evaluator decides: it is about the selection, not a value
        ["eq"]         = Equal,
        ["ne"]         = NotEqual,
        ["gt"]         = (actual, operand) => Compare(actual, operand, ">",  order => order > 0),
        ["gte"]        = (actual, operand) => Compare(actual, operand, ">=", order => order >= 0),
        ["lt"]         = (actual, operand) => Compare(actual, operand, "<",  order => order < 0),
        ["lte"]        = (actual, operand) => Compare(actual, operand, "<=", order => order <= 0),
        ["contains"]   = Contains,
        ["in"]         = In,
        ["matches"]    = Matches,
        ["startsWith"] = (actual, operand) => StringOperator(actual, operand, "start with", (a, o) => a.StartsWith(o, StringComparison.Ordinal)),
        ["endsWith"]   = (actual, operand) => StringOperator(actual, operand, "end with",   (a, o) => a.EndsWith(o, StringComparison.Ordinal)),
        ["count"]      = Count
    };

    internal static IReadOnlyCollection<string> Names => Operators.Keys;

    internal static bool IsOperator(string name) => Operators.ContainsKey(name);

    /// <returns>Null when the value satisfies the operator, otherwise the reason.</returns>
    internal static string? Evaluate(string name, JToken actual, JToken operand) => Operators[name](actual, operand);

    #region Operands

    /// <returns>Null when the operand suits the operator, otherwise what is wrong with it.</returns>
    internal static string? ValidateOperand(string name, JToken operand) => name switch
    {
        "exists"                         => operand.Type == JTokenType.Boolean ? null : "takes true or false",
        "gt" or "gte" or "lt" or "lte"   => operand.Type is JTokenType.Integer or JTokenType.Float ? null : "takes a number",
        "in"                             => operand.Type == JTokenType.Array ? null : "takes a list",
        "startsWith" or "endsWith"       => operand.Type == JTokenType.String ? null : "takes text",
        "count"                          => operand is { Type: JTokenType.Integer } && operand.Value<long>() >= 0 ? null : "takes a whole number of zero or more",
        "matches"                        => ValidateRegex(operand),
        "contains"                       => operand.Type is JTokenType.Object or JTokenType.Array or JTokenType.Null ? "takes a text or a number or a boolean" : null,
        _                                => null
    };

    private static string? ValidateRegex(JToken operand)
    {
        if (operand.Type != JTokenType.String) return "takes a regular expression as text";

        return PatternRules.Problem(operand.Value<string>()!) is { } problem
            ? $"is not a valid regular expression ({problem})"
            : null;
    }

    #endregion

    #region Checks

    private static string? Equal(JToken actual, JToken operand) =>
        JToken.DeepEquals(actual, operand) ? null : $"expected {Show(operand)}, actual {Show(actual)}";

    private static string? NotEqual(JToken actual, JToken operand) =>
        JToken.DeepEquals(actual, operand) ? $"expected a value other than {Show(operand)}, actual {Show(actual)}" : null;

    // Two integers compare exactly (an id above 2^53 is not rounded to its neighbour); anything else as a double.
    private static string? Compare(JToken actual, JToken operand, string symbol, Func<int, bool> holds)
    {
        if (actual.Type is not (JTokenType.Integer or JTokenType.Float))
            return $"the value is {Article(actual)}, not a number (actual {Show(actual)})";

        var order = actual.Type == JTokenType.Integer && operand.Type == JTokenType.Integer
            ? System.Numerics.BigInteger.Compare(actual.ToObject<System.Numerics.BigInteger>(), operand.ToObject<System.Numerics.BigInteger>())
            : JsonText.ToDouble(actual).CompareTo(JsonText.ToDouble(operand));
        return holds(order) ? null : $"expected {symbol} {Show(operand)}, actual {Show(actual)}";
    }

    private static string? Contains(JToken actual, JToken operand) => actual.Type switch
    {
        JTokenType.String when operand.Type == JTokenType.String =>
            actual.Value<string>()!.Contains(operand.Value<string>()!, StringComparison.Ordinal)
                ? null
                : $"expected it to contain {Show(operand)}, actual {Show(actual)}",
        JTokenType.String => $"a text can only contain text, but the operand is {Article(operand)}",
        JTokenType.Array  => ((JArray)actual).Any(item => JToken.DeepEquals(item, operand))
            ? null
            : $"expected the array to contain {Show(operand)}, actual {Show(actual)}",
        _ => $"contains applies to text or an array, but the value is {Article(actual)} (actual {Show(actual)})"
    };

    private static string? In(JToken actual, JToken operand) =>
        ((JArray)operand).Any(option => JToken.DeepEquals(actual, option))
            ? null
            : $"expected one of {Show(operand)}, actual {Show(actual)}";

    private static string? Matches(JToken actual, JToken operand) =>
        Regex.IsMatch(JsonText.ToInvariantString(actual), operand.Value<string>()!)
            ? null
            : $"expected a match for {Show(operand)}, actual {Show(actual)}";

    private static string? StringOperator(JToken actual, JToken operand, string verb, Func<string, string, bool> holds)
    {
        if (actual.Type != JTokenType.String)
            return $"the value is {Article(actual)}, not text (actual {Show(actual)})";

        return holds(actual.Value<string>()!, operand.Value<string>()!)
            ? null
            : $"expected it to {verb} {Show(operand)}, actual {Show(actual)}";
    }

    private static string? Count(JToken actual, JToken operand)
    {
        if (actual is not JArray array)
            return $"count applies to an array, but the value is {Article(actual)}";

        return array.Count == operand.Value<long>() ? null : $"expected {Show(operand)}, actual {array.Count}";
    }

    #endregion

    internal static string Show(JToken token) => token.ToString(Formatting.None);

    // "a string", "a number", "an array": the type named in a failure about a value of the wrong kind.
    private static string Article(JToken token)
    {
        var name = token.Type switch
        {
            JTokenType.Integer or JTokenType.Float => "number",
            JTokenType.String                      => "string",
            JTokenType.Boolean                     => "boolean",
            JTokenType.Array                       => "array",
            JTokenType.Object                      => "object",
            JTokenType.Null                        => "null",
            var other                              => other.ToString().ToLower(CultureInfo.InvariantCulture)
        };
        return (name[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an " : "a ") + name;
    }
}
