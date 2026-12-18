using System.IO;
using ConfIT.Config;
using ConfIT.Extension;
using ConfIT.Matching;
using ConfIT.Reporting;
using ConfIT.Runner.Boot;
using ConfIT.Runner.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ConfIT;

/// <summary>
/// Creates fully-wired <see cref="BootstrappedSuite"/> instances from a YAML config file.
/// Handles the adapter chain (<c>ToSuiteConfig</c>, <c>ToTestFilter</c>,
/// <c>ToAuthTokenProvider</c>), folder creation, and infrastructure startup internally —
/// consumers only write project-specific setup (e.g. DB seeding).
/// </summary>
public static class SuiteBootstrapper
{
    /// <summary>
    /// Bootstraps a component test suite where the application under test runs in-process
    /// via <see cref="TestSuiteInitializer{TStartup}"/>.
    /// </summary>
    /// <remarks>
    /// If the YAML auth block uses <c>oauth2-client-credentials</c>, the token endpoint
    /// must be reachable before this method is called (i.e. any stub WireMock server
    /// must already be running — the caller owns that lifecycle). The token request happens
    /// once, eagerly, before the in-process host starts.
    /// </remarks>
    /// <typeparam name="TStartup">The application's entry-point class (Program or Startup).</typeparam>
    /// <param name="configFile">Path to the suite YAML config file (e.g. "suite.config.yaml").</param>
    /// <param name="configureServices">Optional DI overrides applied to the in-process host.</param>
    /// <param name="onStarted">
    /// Optional callback invoked after the host is ready — use for DB seeding and other
    /// project-specific initialisation that needs the service container.
    /// </param>
    /// <param name="customMatchers">Optional custom semantic matchers to register.</param>
    public static BootstrappedSuite ForComponent<TStartup>(
        string configFile,
        Action<IServiceCollection>?                      configureServices = null,
        Action<IServiceProvider>?                        onStarted         = null,
        Dictionary<string, SemanticMatcherFunc>?         customMatchers    = null)
        where TStartup : class
    {
        var cfg          = SuiteConfiguration.LoadComponent(configFile);
        if (cfg.Startup.IsCommand)
            throw new InvalidOperationException(
                $"'{configFile}' sets component.startup.mode 'command': start it with SuiteBootstrapper.ForCommand(...), " +
                "not ForComponent<T> (which runs the service in-process from startup.settings).");
        var hooks        = SuiteHooks.Load(cfg.Hooks);          // before anything starts: a bad hook file leaves nothing running
        var authProvider = cfg.ToAuthTokenProvider();
        var initializer  = new TestSuiteInitializer<TStartup>(cfg.Startup.Settings!, configureServices, authProvider);

        return StopOnFailure(initializer, () =>
        {
            onStarted?.Invoke(initializer.Services);
            return Assemble(initializer.TestHttpClient, cfg.ToSuiteConfig(), cfg.ToTestFilter(), customMatchers, hooks,
                (context, collector) => new BootstrappedSuite(context, initializer, collector, initializer.Services, hooks: hooks));
        });
    }

    /// <summary>
    /// Bootstraps a component test suite where the application under test is launched as
    /// an external process via <see cref="AppLauncher"/>.
    /// </summary>
    /// <remarks>
    /// If the YAML auth block uses <c>oauth2-client-credentials</c>, the token endpoint
    /// must be reachable before this method is called (i.e. any stub WireMock server
    /// must already be running — the caller owns that lifecycle).
    /// </remarks>
    public static BootstrappedSuite ForCommand(
        string configFile,
        Dictionary<string, SemanticMatcherFunc>? customMatchers = null)
    {
        var cfg          = SuiteConfiguration.LoadComponent(configFile);
        var hooks        = SuiteHooks.Load(cfg.Hooks);          // before the application is launched
        var launcher     = AppLauncher.Start(cfg.ToAppLauncherConfig());

        return StopOnFailure(launcher, () =>
        {
            var authProvider = cfg.ToAuthTokenProvider();          // an OAuth2 token is requested here, eagerly
            var httpClient   = TestHttpClient.Create(cfg.Api.Url!, authProvider);
            return Assemble(httpClient, cfg.ToSuiteConfig(), cfg.ToTestFilter(), customMatchers, hooks,
                (context, collector) => new BootstrappedSuite(context, launcher, collector, ownedHttpClient: httpClient, hooks: hooks));
        });
    }

    /// <summary>
    /// Bootstraps an integration test suite that points at an already-running service.
    /// </summary>
    /// <param name="configFile">Path to the suite YAML config file.</param>
    /// <param name="environment">
    /// Optional environment name (e.g. "staging"). Falls back to the
    /// <c>TEST_ENVIRONMENT</c> env var, then the YAML <c>default</c> property.
    /// </param>
    /// <param name="customMatchers">Optional custom semantic matchers to register.</param>
    public static BootstrappedSuite ForIntegration(
        string configFile,
        string? environment                                  = null,
        Dictionary<string, SemanticMatcherFunc>? customMatchers = null)
    {
        var cfg          = SuiteConfiguration.LoadIntegration(configFile, environment);
        var hooks        = SuiteHooks.Load(cfg.Hooks);
        var authProvider = cfg.ToAuthTokenProvider();
        var httpClient   = TestHttpClient.Create(cfg.Api.Url!, authProvider);

        return Assemble(httpClient, cfg.ToSuiteConfig(), cfg.ToTestFilter(), customMatchers, hooks,
            (context, collector) => new BootstrappedSuite(context, infrastructure: null, collector, ownedHttpClient: httpClient, hooks: hooks));
    }

    // The part every startup mode shares: the context the tests run in, the suite around it, then the setup hook. A
    // failing setup step aborts the startup, which disposes whatever the bootstrap started (in-process host, launched
    // application), and the error reaches the fixture's constructor.
    private static BootstrappedSuite Assemble(
        TestHttpClient                                         httpClient,
        SuiteConfig                                            config,
        TestFilter?                                            filter,
        Dictionary<string, SemanticMatcherFunc>?               customMatchers,
        SuiteHooks?                                            hooks,
        Func<TestSuiteContext, TestResultCollector, BootstrappedSuite> createSuite)
    {
        var resultCollector = new TestResultCollector();
        var context = new TestSuiteContext(
            HttpClient:      httpClient,
            Config:          Hydrate(config, customMatchers),
            Filter:          filter,
            ResultCollector: resultCollector);
        var suite = createSuite(context, resultCollector);

        try
        {
            hooks?.RunSetup(context);
            return suite;
        }
        catch
        {
            suite.AbortStartup();
            throw;
        }
    }

    // What the bootstrap started (a launched application, an in-process host) is stopped when a later step fails (an
    // OAuth2 token request, onStarted, the setup hook), so a failed startup never leaves a process holding the port.
    // Disposing twice is safe: a failed setup hook has already disposed the suite, and the host with it.
    private static BootstrappedSuite StopOnFailure(IDisposable started, Func<BootstrappedSuite> rest)
    {
        try
        {
            return rest();
        }
        catch
        {
            try { started.Dispose(); }
            catch { /* the startup error below is the one to report */ }
            throw;
        }
    }

    // Resolves the response folder to an absolute path and ensures it exists.
    // Applies custom matchers when provided.
    private static SuiteConfig Hydrate(
        SuiteConfig                              config,
        Dictionary<string, SemanticMatcherFunc>? customMatchers)
    {
        if (!string.IsNullOrWhiteSpace(config.ApiResponseFolder))
        {
            var fullPath = Directory
                .CreateDirectory(Path.GetFullPath(
                    Path.Combine(Environment.CurrentDirectory, config.ApiResponseFolder)))
                .FullName;
            config.ApiResponseFolder = fullPath;
        }

        if (customMatchers is not null)
        {
            SemanticMatcher.ValidateCustomNames(customMatchers);     // before anything runs, not in each test
            config.CustomMatchers = customMatchers;
        }

        return config;
    }
}
