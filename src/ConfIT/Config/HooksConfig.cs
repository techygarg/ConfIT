namespace ConfIT.Config;

/// <summary>
///     Suite hooks from <c>hooks:</c> in <c>suite.config.yaml</c>. Each names a DSL file (steps written like tests,
///     name -> step) relative to the test output folder, outside the folder <c>TestReader</c> scans. Setup runs before
///     the suite's first test; teardown runs when the suite is disposed, before the summary and while the service
///     under test is still running. Only suites created by <c>SuiteBootstrapper</c> run hooks.
/// </summary>
public sealed class HooksConfig
{
    public string? Setup { get; set; }
    public string? Teardown { get; set; }
}
