using Newtonsoft.Json;

namespace ConfIT.Matching;

/// <summary>
///     Prepares the two body copies for a plain diff when the test relaxes matching. <c>subset</c> removes the
///     properties the expectation does not have; <c>arrayOrder: any</c> lines the elements of each array up with
///     the expected ones. The diff afterwards only sees same-position pairs, so a mismatch is still reported as the
///     field that differs. An element with no counterpart is removed from its array and reported on its own.
/// </summary>
internal static class BodyAligner
{
    private const int ExcerptLength = 200;

    /// <returns>One failure per array element that has no counterpart on the other side.</returns>
    internal static IReadOnlyList<string> Align(JToken actual, JToken expected, MatchSettings settings)
    {
        var failures = new List<string>();
        AlignNode(actual, expected, settings, failures);
        return failures;
    }

    private static void AlignNode(JToken actual, JToken expected, MatchSettings settings, List<string> failures)
    {
        switch (actual, expected)
        {
            case (JObject actualObject, JObject expectedObject):
                AlignObject(actualObject, expectedObject, settings, failures);
                break;
            case (JArray actualArray, JArray expectedArray):
                AlignArray(actualArray, expectedArray, settings, failures);
                break;
        }
    }

    private static void AlignObject(JObject actual, JObject expected, MatchSettings settings, List<string> failures)
    {
        foreach (var property in actual.Properties().ToList())
            if (expected.TryGetValue(property.Name, out var expectedValue))
                AlignNode(property.Value, expectedValue, settings, failures);
            else if (settings.Subset)
                property.Remove();
    }

    private static void AlignArray(JArray actual, JArray expected, MatchSettings settings, List<string> failures)
    {
        if (!settings.AnyOrder)
        {
            for (var i = 0; i < Math.Min(actual.Count, expected.Count); i++)
                AlignNode(actual[i], expected[i], settings, failures);
            return;
        }

        var path           = DisplayPath(expected);
        var actualItems    = actual.ToList();
        var expectedItems  = expected.ToList();
        var partnerOf      = ArrayPairing.Pair(actualItems, expectedItems, settings);
        var alignedActual  = new List<JToken>();
        var keptExpected   = new List<JToken>();

        for (var e = 0; e < expectedItems.Count; e++)
        {
            if (partnerOf[e] < 0)
            {
                failures.Add($"Array '{path}': expected element has no counterpart in the response: {Excerpt(expectedItems[e])}");
                continue;
            }

            // Paired by similarity, not equal: say which expected element it is, since the diff below names positions.
            if (!ArrayPairing.Matches(actualItems[partnerOf[e]], expectedItems[e], settings))
                failures.Add($"Array '{path}': expected element {Excerpt(expectedItems[e])} has no exact counterpart; " +
                             $"its closest match in the response is {Excerpt(actualItems[partnerOf[e]])}");

            alignedActual.Add(actualItems[partnerOf[e]]);
            keptExpected.Add(expectedItems[e]);
        }

        var paired = new HashSet<int>(partnerOf.Where(a => a >= 0));
        for (var a = 0; a < actualItems.Count; a++)
            if (!paired.Contains(a))
                failures.Add($"Array '{path}': the response has an element that was not expected: {Excerpt(actualItems[a])}");

        actual.RemoveAll();
        expected.RemoveAll();
        foreach (var item in alignedActual) actual.Add(item);
        foreach (var item in keptExpected) expected.Add(item);

        for (var i = 0; i < alignedActual.Count; i++)
            AlignNode(alignedActual[i], keptExpected[i], settings, failures);
    }

    internal static string DisplayPath(JToken token) => string.IsNullOrEmpty(token.Path) ? "(root)" : token.Path;

    private static string Excerpt(JToken token)
    {
        var text = token.ToString(Formatting.None);
        return text.Length <= ExcerptLength ? text : text[..ExcerptLength] + "…";
    }
}
