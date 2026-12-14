using ConfIT.Config;
using ConfIT.Config.AuthProvider;
using ConfIT.Contract;
using ConfIT.Runner.Boot;

namespace ConfIT.Extension;

public static class SuiteConfigurationExtensions
{
    public static SuiteConfig ToSuiteConfig(this ComponentConfig config)
    {
        var suiteConfig = BuildSuiteConfig(config.Api, config.Folders, config.RedactHeaders, config.Matcher);
        suiteConfig.MockServerUrl        = config.Mock?.Url ?? string.Empty;
        suiteConfig.EnableMockServerLogs = config.Mock?.EnableLogs ?? false;
        return suiteConfig;
    }

    public static SuiteConfig ToSuiteConfig(this IntegrationConfig config) =>
        BuildSuiteConfig(config.Api, config.Folders, config.RedactHeaders, config.Matcher);

    // What a component and an integration section have in common; only a component section has a mock server.
    private static SuiteConfig BuildSuiteConfig(
        ApiConfig api, FolderConfig? folders, List<string>? redactHeaders, MatcherConfig? matcher) =>
        new()
        {
            ApiServerUrl       = api.Url ?? string.Empty,
            ApiResponseFolder  = folders?.Response ?? string.Empty,
            RequestBodyFolder  = folders?.RequestBody ?? string.Empty,
            ResponseBodyFolder = folders?.ResponseBody ?? string.Empty,
            RedactHeaders      = redactHeaders ?? new List<string>(),
            MatcherMode        = matcher?.Mode,
            MatcherArrayOrder  = matcher?.ArrayOrder
        };

    public static TestFilter? ToTestFilter(this ComponentConfig config)
    {
        return BuildFilter(config.Filter);
    }

    public static TestFilter? ToTestFilter(this IntegrationConfig config)
    {
        return BuildFilter(config.Filter);
    }

    public static AppLauncherConfig ToAppLauncherConfig(this ComponentConfig config)
    {
        if (!config.Startup.IsCommand)
            throw new InvalidOperationException(
                $"ToAppLauncherConfig() requires startup.mode to be '{StartupConfig.CommandMode}', " +
                $"but it is '{config.Startup.Mode}'. An in-process suite starts with SuiteBootstrapper.ForComponent<TStartup>(...).");

        return new AppLauncherConfig
        {
            Command     = config.Startup.Command!,
            StopCommand = config.Startup.StopCommand,
            Readiness   = config.Startup.Readiness!,
            Env         = config.Startup.Env ?? new Dictionary<string, string>()
        };
    }

    public static IAuthTokenProvider? ToAuthTokenProvider(this ComponentConfig config) =>
        BuildAuthProvider(config.Auth);

    public static IAuthTokenProvider? ToAuthTokenProvider(this IntegrationConfig config) =>
        BuildAuthProvider(config.Auth);

    private static IAuthTokenProvider? BuildAuthProvider(AuthConfig? auth)
    {
        if (auth is null) return null;
        return auth.Type switch
        {
            "bearer"                    => new BearerAuthTokenProvider(auth.Token!, auth.HeaderKey),
            "oauth2-client-credentials" => new OAuth2ClientCredentialsProvider(auth),
            "api-key"                   => new ApiKeyAuthTokenProvider(auth.HeaderKey!, auth.Value!),
            _                           => throw new InvalidOperationException(
                                               $"Unknown auth type '{auth.Type}'.")
        };
    }

    private static TestFilter? BuildFilter(FilterConfig? filter)
    {
        if (filter is null) return null;
        return filter.Strategy == "tags"
            ? TestFilter.CreateForTagsFromEnvVariable(filter.EnvVariable!)
            : TestFilter.CreateForTestsFromEnvVariable(filter.EnvVariable!);
    }
}
