using ConfIT.Config.AuthProvider;
using ConfIT.Runner.Boot;

namespace ConfIT.Config;

public sealed class ComponentConfig
{
    public StartupConfig Startup { get; set; } = new();
    public ApiConfig     Api     { get; set; } = new();
    public AuthConfig?   Auth    { get; set; }
    public MockConfig?   Mock    { get; set; }
    public FolderConfig? Folders { get; set; }
    public FilterConfig? Filter  { get; set; }

    /// <summary>Header names a failure report masks, beyond the defaults. See <see cref="SuiteConfig.RedactHeaders" />.</summary>
    public List<string>? RedactHeaders { get; set; }

    /// <summary>Suite-wide defaults for how response bodies are compared.</summary>
    public MatcherConfig? Matcher { get; set; }

    /// <summary>DSL files of steps to run before the first test and when the suite is disposed.</summary>
    public HooksConfig? Hooks { get; set; }
}
