using System.Text.RegularExpressions;
using ConfIT.Reader;
using ConfIT.Model;
using JsonDiffPatchDotNet;
using Newtonsoft.Json;

namespace ConfIT.Matching;

public static class ResultMatcher
{
    private const string Wildcard = "*";

    private static readonly Regex ArrayIndexRegex = new(@"\[\d+\]", RegexOptions.Compiled);

    // Simple: JsonDiffPatch's default diffs a string of 50 characters or more as a text patch, which the delta
    // formatter cannot show as an expected and an actual value.
    private static readonly Options DiffOptions = new() { TextDiff = TextDiffMode.Simple };

    /// <summary>
    ///     Compares a response body with the expected one. Neither argument is changed: every step works on copies.
    ///     Every failure is collected, in this order: each semantic matcher, each pattern, each array element with no
    ///     counterpart (<c>arrayOrder: any</c>), then the structural diff of what is left. <c>matcher.mode: subset</c>
    ///     drops the response properties the expectation lacks first, <c>matcher.arrayOrder: any</c> lines arrays up. A field a matcher or pattern handled, and every ignored field, is not part of that
    ///     diff, so a wrong field is reported once. The <c>matcher.assert</c> entries on <c>$.body</c> are judged here
    ///     too and reported first; an entry on the status code or the headers needs the whole response, so it is left
    ///     to the test pipeline.
    /// </summary>
    /// <exception cref="ArgumentException">a <c>matcher.assert</c> entry on the body is malformed</exception>
    public static MatchResult MatchResponseBody(
        JToken actualResponse,
        JToken? expectedResponse,
        Matcher? matcher,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers = null)
    {
        // The pipeline judges the assertions on the whole response document before it calls the overload below,
        // which only takes the values they judge out of the diff. A direct caller has the body alone.
        var bodyRules = matcher?.Assert?.Where(rule => AssertionEvaluator.IsBodyPath(rule.Path)).ToList();
        AssertionEvaluator.Validate(bodyRules);
        var assertFailures = AssertionEvaluator.Evaluate(bodyRules, new JObject { ["body"] = actualResponse.DeepClone() });

        var result = MatchResponseBody(actualResponse, expectedResponse, matcher, customMatchers, bodyTextStated: false);
        return assertFailures.Count == 0 ? result : MatchResult.Failed(assertFailures.Concat(result.Failures).ToList());
    }

    /// <param name="bodyTextStated">The test also states the raw response text (<c>api.response.bodyText</c>).</param>
    internal static MatchResult MatchResponseBody(
        JToken actualResponse,
        JToken? expectedResponse,
        Matcher? matcher,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers,
        bool bodyTextStated)
    {
        var textIsStated = bodyTextStated || matcher is { Assert.Count: > 0 } or { Semantic.Count: > 0 };

        // Before DeepClone: a clone drops the annotation that says the body was empty or not JSON.
        var bodyPresenceFailure = BodyPresence.Check(actualResponse, expectedResponse, textIsStated);
        if (bodyPresenceFailure is not null)
            return bodyPresenceFailure;

        // A text or XML response with no expected body, where the test states what the text is, is not compared
        // exactly: the copy of the response stands in for it, so semantic matchers and assertions still run and the
        // diff has nothing to report.
        var notCompared = BodyPresence.IsNotCompared(actualResponse, expectedResponse, textIsStated);
        var actual      = actualResponse.DeepClone();
        var expected    = notCompared ? actual.DeepClone() : expectedResponse?.DeepClone();

        var failures = SemanticMatcher.Evaluate(actual, expected, matcher?.Semantic, customMatchers)
            .Select(failure => failure.Message)
            .ToList();
        failures.AddRange(ApplyPatternMatcher(actual, matcher?.Pattern));
        ApplyIgnoreMatcher(actual, matcher?.Ignore);
        ApplyIgnoreMatcher(expected, matcher?.Ignore);
        ClaimAssertedValues(actual, expected, AssertionEvaluator.BodyPaths(matcher?.Assert));

        var settings = MatchSettings.From(matcher);
        if (!settings.IsDefault && expected is not null)
            failures.AddRange(BodyAligner.Align(actual, expected, settings));

        // A direct caller can pass an omitted body as C# null: JsonDiffPatch reads that as an empty string, which
        // differs from a null token. The pipeline always passes a null token (JSON round-trip).
        var differ = new JsonDiffPatch(DiffOptions);
        var diff   = differ.Diff(actual, expected ?? JValue.CreateNull());

        // Only when something already differs: elements that are in the response but at another position are
        // reported as moved, so the diff below shows what really differs instead of a cascade of position changes.
        if (diff is not null && !settings.AnyOrder && expected is not null)
        {
            var moves = BodyAligner.DetectMoves(actual, expected);
            if (moves.Count > 0)
            {
                failures.AddRange(moves);
                diff = differ.Diff(actual, expected);
            }
        }

        if (diff is not null)
            failures.Add(DeltaFormatter.Format(diff));

        return failures.Count == 0 ? MatchResult.Ok : MatchResult.Failed(failures);
    }

    // A pattern that addresses no field is not a failure: a wildcard path over an empty array must keep passing.
    // A field that does not match is reported here and removed, so the diff does not list it again.
    private static List<string> ApplyPatternMatcher(JToken actual, Dictionary<string, string>? patterns)
    {
        var failures = new List<string>();
        if (patterns is not { Count: > 0 }) return failures;

        foreach (var (keyWithParent, regex) in patterns)
        {
            var (key, parents) = ExtractKeyAndParentPath(keyWithParent);
            foreach (var property in FindProperties(actual, key, BuildParentTemplate(parents)).ToList())
            {
                var text = JsonText.ToInvariantString(property.Value);
                if (!string.IsNullOrWhiteSpace(regex) && !Regex.IsMatch(text, regex))
                    failures.Add($"field '{property.Path}' [pattern {regex}]: value '{Display(property.Value, text)}' does not match");

                property.Remove();
            }
        }

        return failures;
    }

    private static string Display(JToken value, string text) =>
        value is JValue ? text : value.ToString(Formatting.None);

    // A body value a matcher.assert entry judges leaves the exact comparison, on both sides, so it is never judged
    // twice and an expected placeholder for it is not compared with the real value.
    private static void ClaimAssertedValues(JToken actual, JToken? expected, IEnumerable<string> bodyPaths)
    {
        foreach (var path in bodyPaths)
            foreach (var body in new[] { actual, expected })
                if (body is not null)
                    foreach (var value in body.SelectTokens(path).ToList())
                        SemanticMatcher.Claim(value);
    }

    private static void ApplyIgnoreMatcher(JToken? token, List<string>? ignore)
    {
        if (token is null || ignore is not { Count: > 0 }) return;

        foreach (var keyWithParent in ignore)
        {
            var (key, parents) = ExtractKeyAndParentPath(keyWithParent);
            foreach (var property in FindProperties(token, key, BuildParentTemplate(parents)).ToList())
                property.Remove();
        }
    }

    private static IEnumerable<JProperty> FindProperties(JToken token, string key, string parentTemplate)
    {
        if (token is not JContainer container) yield break;

        foreach (var child in container.Children())
        {
            if (child is JProperty property && key.Equals(property.Name) && IsParentMatching(property, parentTemplate))
                yield return property;

            foreach (var nested in FindProperties(child, key, parentTemplate))
                yield return nested;
        }
    }

    private static bool IsParentMatching(JProperty prop, string parentTemplate)
    {
        // Empty template must keep matching any parent unconditionally — this short-circuit
        // must stay first and must not be folded into the normalized comparison below.
        if (string.IsNullOrWhiteSpace(parentTemplate))
            return true;

        var parentPath = prop.Parent!.Path;

        // No array indices on either side means the raw paths are already comparable —
        // skip the regex normalization pass entirely in that (common) case.
        if (!parentTemplate.Contains("[*]") && !parentPath.Contains('['))
            return parentPath.Equals(parentTemplate);

        return NormalizeArrayIndices(parentPath).Equals(parentTemplate);
    }

    private static string NormalizeArrayIndices(string path) =>
        ArrayIndexRegex.Replace(path, "[*]");

    private static string BuildParentTemplate(string parentsKey)
    {
        var template = "";
        foreach (var segment in parentsKey.Split('.'))
            template += segment == Wildcard ? "[*]" : (template.Length > 0 ? "." : "") + segment;

        return template;
    }

    private static (string key, string parents) ExtractKeyAndParentPath(string keyWithParents)
    {
        var parts = keyWithParents.Split("__").ToList();
        var key   = parts.Last();
        parts.RemoveAt(parts.Count - 1);
        return (key, string.Join('.', parts));
    }
}
