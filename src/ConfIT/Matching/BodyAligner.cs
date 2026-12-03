using ConfIT.Reporting;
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

    #region Alignment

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
        var partnerOf      = Pair(actualItems, expectedItems, settings);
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
            if (!Matches(actualItems[partnerOf[e]], expectedItems[e], settings))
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

    #endregion

    #region Moved elements

    /// <summary>
    ///     For arrays compared by position: finds elements that are equal to an expected element at a different
    ///     index, reports each as a move and puts it at its expected index in <paramref name="actual" />, so the diff
    ///     that follows shows only what really differs. Meant for the failure path: it is not run when the bodies match.
    /// </summary>
    /// <returns>One failure per moved element.</returns>
    internal static IReadOnlyList<string> DetectMoves(JToken actual, JToken expected)
    {
        var failures = new List<string>();
        DetectMovesIn(actual, expected, failures);
        return failures;
    }

    private static void DetectMovesIn(JToken actual, JToken expected, List<string> failures)
    {
        switch (actual, expected)
        {
            case (JObject actualObject, JObject expectedObject):
                foreach (var property in actualObject.Properties())
                    if (expectedObject.TryGetValue(property.Name, out var expectedValue))
                        DetectMovesIn(property.Value, expectedValue, failures);
                break;

            case (JArray actualArray, JArray expectedArray):
                MoveElements(actualArray, expectedArray, failures);
                for (var i = 0; i < Math.Min(actualArray.Count, expectedArray.Count); i++)
                    DetectMovesIn(actualArray[i], expectedArray[i], failures);
                break;
        }
    }

    private static void MoveElements(JArray actual, JArray expected, List<string> failures)
    {
        var shared    = Math.Min(actual.Count, expected.Count);
        var unsettled = new SortedSet<int>(Enumerable.Range(0, shared).Where(i => !JToken.DeepEquals(actual[i], expected[i])));
        var freeSlots = new SortedSet<int>(unsettled);
        var moves     = new SortedDictionary<int, int>();           // response position -> expected position

        foreach (var from in unsettled)
        {
            var to = freeSlots
                .Where(slot => slot != from && JToken.DeepEquals(actual[from], expected[slot]))
                .Select(slot => (int?)slot)
                .FirstOrDefault();
            if (to is null) continue;

            moves[from] = to.Value;
            freeSlots.Remove(to.Value);
        }

        if (moves.Count == 0) return;

        var path = DisplayPath(expected);
        foreach (var (from, to) in moves)
            failures.Add($"Array '{path}': an element moved: response position {from}, expected position {to}");

        // Settled elements stay, moved ones go to their expected position, the rest fill the remaining slots in order.
        var items     = actual.ToList();
        var placed    = new JToken?[items.Count];
        var leftovers = new Queue<JToken>();
        for (var i = 0; i < items.Count; i++)
            if (!unsettled.Contains(i))   placed[i] = items[i];
            else if (!moves.ContainsKey(i)) leftovers.Enqueue(items[i]);
        foreach (var (from, to) in moves)
            placed[to] = items[from];
        for (var i = 0; i < placed.Length; i++)
            placed[i] ??= leftovers.Dequeue();

        actual.RemoveAll();
        foreach (var item in placed)
            actual.Add(item!);
    }

    #endregion

    #region Pairing

    // partnerOf[e] is the index of the actual element paired with expected element e, or -1.
    private static int[] Pair(IReadOnlyList<JToken> actual, IReadOnlyList<JToken> expected, MatchSettings settings)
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

    private static bool Matches(JToken actual, JToken expected, MatchSettings settings)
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

    #endregion

    private static string DisplayPath(JToken token) => string.IsNullOrEmpty(token.Path) ? "(root)" : token.Path;

    private static string Excerpt(JToken token)
    {
        var text = token.ToString(Formatting.None);
        return text.Length <= ExcerptLength ? text : text[..ExcerptLength] + "…";
    }
}
