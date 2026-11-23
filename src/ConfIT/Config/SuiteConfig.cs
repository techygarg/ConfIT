using ConfIT.Matching;

namespace ConfIT.Config;

/// <remarks>
/// Infrastructure config bag passed to <see cref="ConfIT.BaseTest"/>.
/// For new suites prefer <see cref="SuiteConfiguration.LoadComponent"/> or
/// <see cref="SuiteConfiguration.LoadIntegration"/> which produce this from YAML.
/// </remarks>
public class SuiteConfig
{
    public string MockServerUrl { get; set; } = string.Empty;
    public bool EnableMockServerLogs { get; set; }
    public string ApiServerUrl { get; set; } = string.Empty;
    public string ApiResponseFolder { get; set; } = string.Empty;
    public string RequestBodyFolder { get; set; } = string.Empty;
    public string ResponseBodyFolder { get; set; } = string.Empty;
    public Dictionary<string, SemanticMatcherFunc> CustomMatchers { get; set; } = new();

    /// <summary>
    ///     Header names whose values a failure report masks, on top of the defaults (Authorization, Proxy-Authorization,
    ///     Cookie, Set-Cookie and the auth provider's own header).
    /// </summary>
    public List<string> RedactHeaders { get; set; } = new();
}