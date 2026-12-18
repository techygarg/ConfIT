namespace ConfIT.Model;

public class HttpTestRequest : HttpPayload
{
    public string Method { get; set; }
    public string Path { get; set; }
    public Dictionary<string, string>? Params { get; set; }
    public GraphqlRequest? Graphql { get; set; }

    /// <summary>Gives up on one attempt after this long; absent means the HttpClient's own timeout applies.</summary>
    public int? TimeoutMs { get; set; }
}
