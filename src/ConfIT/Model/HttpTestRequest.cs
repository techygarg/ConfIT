namespace ConfIT.Model;

public class HttpTestRequest : HttpPayload
{
    // Required in a test file: a request without them is reported, naming the test, before it is sent.
    public string Method { get; set; } = null!;
    public string Path { get; set; } = null!;
    public Dictionary<string, string>? Params { get; set; }
    public GraphqlRequest? Graphql { get; set; }

    /// <summary>Gives up on one attempt after this long; absent means the HttpClient's own timeout applies.</summary>
    public int? TimeoutMs { get; set; }
}
