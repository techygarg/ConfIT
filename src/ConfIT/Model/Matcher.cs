namespace ConfIT.Model;

public class Matcher
{
    public List<string>? Ignore { get; set; }
    public Dictionary<string, string>? Pattern { get; set; }
    public Dictionary<string, string>? Semantic { get; set; }
    public HeaderMatcher? Headers { get; set; }

    /// <summary>Assertions over the response document: a path and operators per entry.</summary>
    public List<AssertRule>? Assert { get; set; }

    /// <summary><c>strict</c> (default) or <c>subset</c>: whether response fields the expectation does not mention are ignored.</summary>
    public string? Mode { get; set; }

    /// <summary><c>ordered</c> (default) or <c>any</c>: whether arrays are compared by position or as multisets.</summary>
    public string? ArrayOrder { get; set; }
}
