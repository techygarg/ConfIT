using ConfIT.Reporting;
using ConfIT.Runner.Http;

namespace ConfIT;

/// <summary>
/// A fully-wired, disposable test suite returned by <see cref="SuiteBootstrapper"/>.
/// Owns the lifecycle of any started infrastructure (in-process server, external process)
/// and the result collector. Pass <see cref="Context"/> to
/// <see cref="BaseTest(TestSuiteContext, Contract.ITestOutputLogger?)"/>.
/// </summary>
public sealed class BootstrappedSuite : IDisposable
{
    private readonly IDisposable?        _infrastructure;
    private readonly TestResultCollector _resultCollector;
    private readonly TestHttpClient?     _ownedHttpClient;
    private readonly SuiteHooks?         _hooks;
    private bool                         _runTeardownHook = true;
    private bool                         _disposed;

    /// <summary>
    /// The runtime context to pass to <see cref="BaseTest"/>.
    /// </summary>
    public TestSuiteContext Context { get; }

    /// <summary>
    /// Service provider from the in-process host. Available only for
    /// in-process component suites (<see cref="SuiteBootstrapper.ForComponent{TStartup}"/>).
    /// Null for command and integration suites.
    /// </summary>
    public IServiceProvider? Services { get; }

    internal BootstrappedSuite(
        TestSuiteContext    context,
        IDisposable?        infrastructure,
        TestResultCollector resultCollector,
        IServiceProvider?   services        = null,
        TestHttpClient?     ownedHttpClient = null,
        SuiteHooks?         hooks           = null)
    {
        Context          = context;
        _infrastructure  = infrastructure;
        _resultCollector = resultCollector;
        Services         = services;
        _ownedHttpClient = ownedHttpClient;
        _hooks           = hooks;
    }

    /// <summary>
    ///     A suite whose setup hook failed: dispose what the bootstrap started (printing the summary, so the failed step
    ///     is visible) without running the teardown hook, which would only try to remove data setup never finished creating.
    /// </summary>
    internal void AbortStartup()
    {
        _runTeardownHook = false;
        Dispose();
    }

    // A failing step is already a recorded row and a printed line. This only guards the hook runner itself (say a mock
    // server that cannot bind): whatever goes wrong, the infrastructure must still be stopped below.
    private void RunTeardownHook()
    {
        try
        {
            _hooks?.RunTeardown(Context);
        }
        catch (Exception exception)
        {
            Console.WriteLine($"{TestColor.Error("  hooks.teardown could not run:")} {exception.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // The teardown hook runs first: its rows belong in the summary and the service must still be up.
        if (_runTeardownHook)
            RunTeardownHook();

        // Print the suite summary before tearing down infrastructure.
        _resultCollector.Dispose();
        _infrastructure?.Dispose();
        _ownedHttpClient?.Dispose();
    }
}
