namespace ConfIT.Matching;

/// <summary>
///     Decides which response element stands for which expected one when <c>arrayOrder: any</c> lets the order differ:
///     an exact pair for as many expected elements as possible, then the most alike of what is left. The expected
///     elements nothing stands for, and the response elements nothing expected, are for the caller to report.
/// </summary>
internal static class ArrayPairing
{
    /// <returns>For each expected element, the index of the response element paired with it; -1 means no partner.</returns>
    internal static int[] Pair(IReadOnlyList<JToken> actual, IReadOnlyList<JToken> expected, MatchSettings settings)
    {
        var partnerOf = MaximumMatching(actual, expected, settings, out var ownerOf);

        // Near pairs for what is left: the most alike first, only when they share at least one value.
        var candidates = (
            from e in Enumerable.Range(0, expected.Count) where partnerOf[e] < 0
            from a in Enumerable.Range(0, actual.Count) where ownerOf[a] < 0
            let score = Similarity(actual[a], expected[e])
            where score > 0
            orderby score descending, e, a
            select (e, a)).ToList();

        foreach (var (e, a) in candidates)
            if (partnerOf[e] < 0 && ownerOf[a] < 0)
            {
                partnerOf[e] = a;
                ownerOf[a]   = e;
            }

        return partnerOf;
    }

    // Exact pairs: every expected element gets a distinct actual element that matches it, found by augmenting paths
    // so that one actual element satisfying several expected ones (subset) cannot starve another.
    private static int[] MaximumMatching(
        IReadOnlyList<JToken> actual, IReadOnlyList<JToken> expected, MatchSettings settings, out int[] ownerOf)
    {
        var compatible = new bool[expected.Count, actual.Count];
        for (var e = 0; e < expected.Count; e++)
            for (var a = 0; a < actual.Count; a++)
                compatible[e, a] = Matches(actual[a], expected[e], settings);

        var partner = Enumerable.Repeat(-1, expected.Count).ToArray();
        var owner   = Enumerable.Repeat(-1, actual.Count).ToArray();

        bool TryAssign(int e, bool[] visited)
        {
            for (var a = 0; a < actual.Count; a++)
            {
                if (!compatible[e, a] || visited[a]) continue;
                visited[a] = true;
                if (owner[a] >= 0 && !TryAssign(owner[a], visited)) continue;

                owner[a]   = e;
                partner[e] = a;
                return true;
            }

            return false;
        }

        for (var e = 0; e < expected.Count; e++)
            TryAssign(e, new bool[actual.Count]);

        ownerOf = owner;
        return partner;
    }

    internal static bool Matches(JToken actual, JToken expected, MatchSettings settings)
    {
        switch (actual, expected)
        {
            case (JObject actualObject, JObject expectedObject):
                return (settings.Subset || actualObject.Count == expectedObject.Count) &&
                       expectedObject.Properties().All(property =>
                           actualObject.TryGetValue(property.Name, out var value) && Matches(value, property.Value, settings));
            case (JArray actualArray, JArray expectedArray):
                if (actualArray.Count != expectedArray.Count) return false;
                if (!settings.AnyOrder)
                    return actualArray.Zip(expectedArray).All(pair => Matches(pair.First, pair.Second, settings));

                var partnerOf = MaximumMatching(actualArray.ToList(), expectedArray.ToList(), settings, out _);
                return partnerOf.All(partner => partner >= 0);
            default:
                return JToken.DeepEquals(actual, expected);
        }
    }

    // How many scalar values the two share at the same paths; used only to pick the closest leftover pair.
    private static int Similarity(JToken actual, JToken expected) => (actual, expected) switch
    {
        (JObject a, JObject e) => e.Properties().Sum(p => a.TryGetValue(p.Name, out var value) ? Similarity(value, p.Value) : 0),
        (JArray a, JArray e)   => a.Zip(e).Sum(pair => Similarity(pair.First, pair.Second)),
        (JValue, JValue)       => JToken.DeepEquals(actual, expected) ? 1 : 0,
        _                      => 0
    };
}
