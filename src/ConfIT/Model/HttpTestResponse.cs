namespace ConfIT.Model;

public class HttpTestResponse : HttpPayload
{
    public int StatusCode { get; set; }

    /// <summary>The raw response text, compared exactly (whitespace and line endings count), after variable injection.</summary>
    public string? BodyText { get; set; }
    public Matcher? Matcher { get; set; }

    /// <summary>Mock responses only: wait this many milliseconds before answering (or before breaking the connection).</summary>
    public int? DelayMs { get; set; }

    /// <summary>Mock responses only: break the connection instead of answering — <c>emptyResponse</c> or <c>malformedChunk</c>.</summary>
    public string? Fault { get; set; }

    /// <summary>Mock responses only: the stub's <c>Content-Type</c>; JSON is assumed only when this and the stub's headers set none.</summary>
    public string? ContentType { get; set; }
    public Dictionary<string, string>? Extract { get; set; }
}
