namespace ConfIT.Matching;

/// <summary>
///     How a field is named in <c>matcher.ignore</c>, <c>matcher.pattern</c> and <c>matcher.semantic</c>: names joined
///     with <c>__</c>, so a YAML key never needs a dot or a bracket (<c>address__city</c>). The three read it differently:
///     <list type="bullet">
///         <item>
///             <c>ignore</c> and <c>pattern</c> walk the whole body for a property by name. A bare name (<c>id</c>) matches
///             at any depth. With parents (<c>address__city</c>) the names above the property must equal the spec's, from
///             the root down, so <c>city</c> inside <c>address</c> inside <c>order</c> does not match; <c>*</c> stands
///             for an array element (<c>items__*__id</c>).
///         </item>
///         <item>
///             <c>semantic</c> reads the path as a JSONPath from the root, with <c>__</c> as the dot
///             (<see cref="ToJsonPath" />): <c>id</c> is the root's <c>id</c> only, an element is <c>items[0]</c>, and
///             there is no <c>*</c>, because a semantic matcher judges one value.
///         </item>
///     </list>
/// </summary>
internal static class FieldPath
{
    private const string Separator = "__";
    private const string Wildcard  = "*";

    /// <summary>The JSONPath a semantic matcher selects with.</summary>
    internal static string ToJsonPath(string path) => path.Replace(Separator, ".");

    /// <summary>Whether a segment of the path is <c>*</c>.</summary>
    internal static bool HasWildcard(string path) => path.Split(Separator).Contains(Wildcard);

    /// <summary>The properties of <paramref name="token" /> that a path from <c>ignore</c> or <c>pattern</c> names.</summary>
    internal static List<JProperty> FindIn(JToken token, string path)
    {
        var parts   = path.Split(Separator).ToList();
        var key     = parts.Last();
        var parents = parts.Take(parts.Count - 1).ToList();
        return FindProperties(token, key, parents).ToList();
    }

    private static IEnumerable<JProperty> FindProperties(JToken token, string key, IReadOnlyList<string> parents)
    {
        if (token is not JContainer container) yield break;

        foreach (var child in container.Children())
        {
            if (child is JProperty property && key.Equals(property.Name) && IsParentMatching(property, parents))
                yield return property;

            foreach (var nested in FindProperties(child, key, parents))
                yield return nested;
        }
    }

    // The names above the field, from the root down, compared name by name with the spec's: a `*` stands for an array
    // element. Comparing names (not JToken.Path strings, which bracket a name with a space or a dot) finds
    // `user profile__id` too. No parents means any depth.
    private static bool IsParentMatching(JProperty prop, IReadOnlyList<string> parents) =>
        parents.Count == 0 || AncestorNames(prop.Parent!).SequenceEqual(parents);

    private static List<string> AncestorNames(JToken token)
    {
        var names = new List<string>();
        for (JToken? current = token; current?.Parent is { } parent; current = parent)
            if (parent is JProperty property) names.Add(property.Name);
            else if (parent is JArray) names.Add(Wildcard);

        names.Reverse();
        return names;
    }
}
