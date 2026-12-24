namespace ConfIT.Matching;

/// <summary>
///     Takes a value that a <c>semantic</c> matcher or a <c>matcher.assert</c> entry has already judged out of the exact
///     comparison, so it is never judged twice and an expected placeholder for it is not compared with the real value.
/// </summary>
internal static class JudgedValues
{
    /// <summary>
    ///     A field leaves the diff with its property. An array element cannot be removed that way (its parent is the
    ///     array, which a property cannot lose), and removing it would shift the indices a later path such as items[1]
    ///     addresses, so it is replaced with null on both sides instead: the diff sees the same value twice.
    /// </summary>
    internal static void LeaveOut(JToken? field)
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

    /// <summary>Leaves out, on both sides, every body value the JSONPaths select.</summary>
    /// <param name="bodyPaths">Relative to the body, as <see cref="AssertionEvaluator.BodyPaths" /> gives them.</param>
    internal static void LeaveOut(JToken actual, JToken? expected, IEnumerable<string> bodyPaths)
    {
        foreach (var path in bodyPaths)
            foreach (var body in new[] { actual, expected })
                if (body is not null)
                    foreach (var value in body.SelectTokens(path).ToList())
                        LeaveOut(value);
    }
}
