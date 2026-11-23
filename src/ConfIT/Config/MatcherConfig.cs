namespace ConfIT.Config;

/// <summary>
///     Suite-wide defaults for how response bodies are compared, from <c>matcher:</c> in <c>suite.config.yaml</c>. A
///     test's own <c>matcher.mode</c> / <c>matcher.arrayOrder</c> wins over these.
/// </summary>
public sealed class MatcherConfig
{
    /// <summary><c>strict</c> or <c>subset</c>.</summary>
    public string? Mode { get; set; }

    /// <summary><c>ordered</c> or <c>any</c>.</summary>
    public string? ArrayOrder { get; set; }
}
