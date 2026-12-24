namespace ConfIT.Model;

public abstract class ApiInteraction
{
    // A file can leave either out; what reads them checks first (a stub with no request is left out, a test without a response is reported).
    public HttpTestRequest Request { get; set; } = null!;
    public HttpTestResponse Response { get; set; } = null!;
}
