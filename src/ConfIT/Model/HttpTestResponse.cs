namespace ConfIT.Model;

public class HttpTestResponse : HttpPayload
{
    public int StatusCode { get; set; }

    /// <summary>The raw response text, compared exactly (whitespace and line endings count), after variable injection.</summary>
    public string? BodyText { get; set; }
    public Matcher? Matcher { get; set; }
    public Dictionary<string, string>? Extract { get; set; }
}
