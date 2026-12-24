namespace ConfIT.Matching;

/// <summary>
///     Names the elements of an ordered array that are in the response but at another position than expected, so the
///     failure says "an element moved" where a plain diff would show a cascade of position changes. It only runs when
///     the comparison already failed, never on bodies that match, and puts each moved element at its expected index
///     in the response copy, so the diff that follows shows only what really differs.
/// </summary>
internal static class MovedElements
{
    /// <summary>Also reorders <paramref name="actual" />: each moved element is put at its expected index.</summary>
    /// <returns>One failure per moved element.</returns>
    internal static IReadOnlyList<string> Detect(JToken actual, JToken expected)
    {
        var failures = new List<string>();
        DetectIn(actual, expected, failures);
        return failures;
    }

    private static void DetectIn(JToken actual, JToken expected, List<string> failures)
    {
        switch (actual, expected)
        {
            case (JObject actualObject, JObject expectedObject):
                foreach (var property in actualObject.Properties())
                    if (expectedObject.TryGetValue(property.Name, out var expectedValue))
                        DetectIn(property.Value, expectedValue, failures);
                break;

            case (JArray actualArray, JArray expectedArray):
                MoveElements(actualArray, expectedArray, failures);
                for (var i = 0; i < Math.Min(actualArray.Count, expectedArray.Count); i++)
                    DetectIn(actualArray[i], expectedArray[i], failures);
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

        var path = BodyAligner.DisplayPath(expected);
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
}
