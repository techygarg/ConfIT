namespace ConfIT.Model;

/// <summary>
///     The <c>matcher.headers</c> block: validates response header values by shape instead of by exact value. A
///     header named here is checked by its rule alone, even when <c>api.response.headers</c> also lists it. Keys are
///     header names, compared case-insensitively.
/// </summary>
public class HeaderMatcher
{
    /// <summary>Header name to regular expression.</summary>
    public Dictionary<string, string>? Pattern { get; set; }

    /// <summary>Header name to semantic matcher specification (built-in or registered), for example <c>isUuid</c>.</summary>
    public Dictionary<string, string>? Semantic { get; set; }
}
