namespace ConfIT.Config;

public sealed class FilterConfig
{
    internal const string TagsStrategy  = "tags";
    internal const string TestsStrategy = "tests";

    public string? Strategy    { get; set; }
    public string? EnvVariable { get; set; }
}
