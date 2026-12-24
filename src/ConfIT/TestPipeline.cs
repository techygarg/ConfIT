using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Threading.Tasks;
using ConfIT.Config;
using ConfIT.Contract;
using ConfIT.Matching;
using ConfIT.Model;
using ConfIT.Reader;
using ConfIT.Reporting;
using ConfIT.Runner;
using ConfIT.Runner.Http;
using ConfIT.Runner.Mock;
using ConfIT.Variable;
using ConfIT.Variable.Exception;

namespace ConfIT;

/// <summary>
///     What happens to one test, in order: whether it runs at all (its file's teardown, its prerequisites, the filter),
///     the variables and the settings it is resolved with, the mock server, the attempts, the variables it extracts and
///     the response it saves, and the row it leaves in the summary. <see cref="BaseTest" /> is the class a consumer
///     inherits and overrides; it hands the two steps a consumer may replace (<c>Verify</c> and saving the response)
///     in as delegates, so an override is reached through the instance, and keeps every protected member itself.
///     <see cref="SuiteHookRunner" /> runs a hook file's steps through the same pipeline with no consumer in between.
/// </summary>
internal sealed class TestPipeline : IDisposable
{
    private readonly SuiteConfig           _config;
    private readonly TestSuiteContext      _context;
    private readonly ITestOutputLogger?    _logger;
    private readonly TestConsole           _console;
    private readonly HeaderRedactor        _redactor;       // the one rule for what the request block masks and a header failure may quote
    private readonly AttemptRunner         _attempts;
    private readonly Action<string, string, JToken> _save;

    /// <param name="logger">Receives the line that says a test was left out.</param>
    /// <param name="console">The buffered output of the test being run; its writer is the owner's to choose.</param>
    /// <param name="verify">Checks a response against the expected body; null for the library's own check.</param>
    /// <param name="save">Saves a response: folder, test name, body; null for the library's own file.</param>
    internal TestPipeline(
        TestSuiteContext context, ITestOutputLogger? logger, TestConsole console,
        Action<HttpResponseMessage, JToken, JToken?, TestApi>? verify = null,
        Action<string, string, JToken>? save = null)
    {
        _context  = context;
        _config   = context.Config;
        _logger   = logger;
        _console  = console;
        _save     = save ?? ApiResponseFile.Save;
        _redactor = new HeaderRedactor(_config.RedactHeaders, context.HttpClient.AuthHeaderName);

        if (!string.IsNullOrWhiteSpace(_config.MockServerUrl))
            MockServer = new HttpMockServer(_config.MockServerUrl, _config.EnableMockServerLogs);

        _attempts = new AttemptRunner(context.HttpClient, MockServer, console, verify ?? Verify);
    }

    /// <summary>The test's mock server, or null when the suite has none.</summary>
    internal HttpMockServer? MockServer { get; }

    public void Dispose() => MockServer?.Dispose();

    #region Reading and running

    /// <summary>Whether the suite's filter leaves the test out.</summary>
    internal bool Excludes(string testName, TestCase testCase) =>
        _context.Filter is not null && _context.Filter.Excludes(testName, testCase);

    /// <exception cref="InvalidDataException">the test has no <c>api</c> block, or no <c>api.request</c> or <c>api.response</c></exception>
    internal TestCase Read(string testName, JToken test, string? sourceFile)
    {
        try
        {
            return TestCaseResolver.FromDefinition(testName, test, _config.RequestBodyFolder, _config.ResponseBodyFolder);
        }
        catch (Exception)
        {
            // A test that cannot be read never reaches Run, so it is recorded as failed here: it gets a row in the
            // summary and a test that depends on it is skipped for that reason.
            RecordStatus(testName, TestRunStatus.Failed, sourceFile: sourceFile);
            throw;
        }
    }

    /// <summary>Leaves the test out, or runs it; a failure is rethrown unchanged after its row is recorded.</summary>
    internal async Task Run(string testName, TestCase testCase, string? sourceFile)
    {
        if (TrySkipTeardownOfAFileThatDidNotRun(testName, testCase, sourceFile)) return;
        if (TrySkipForDependency(testName, testCase, sourceFile)) return;
        if (!testCase.Teardown && TrySkipForFilter(testName, testCase, sourceFile)) return;   // teardown ignores filters
        await RunTest(testName, testCase, sourceFile);
    }

    // A file's teardown step runs when at least one of the file's tests ran, passed or failed. When every test was
    // skipped (by a filter or a dependency) nothing was created, so there is nothing to clean up.
    private bool TrySkipTeardownOfAFileThatDidNotRun(string testName, TestCase testCase, string? sourceFile)
    {
        if (!testCase.Teardown || testCase.TeardownFor is null) return false;
        if (TestDependencyStore.Instance.HasRun(testCase.TeardownFor)) return false;

        SkipTest(testName, sourceFile, "no test of this file ran");
        return true;
    }

    private bool TrySkipForDependency(string testName, TestCase testCase, string? sourceFile)
    {
        (string Name, TestRunStatus Status)? blocked;
        try
        {
            blocked = TestDependencyStore.Instance.CheckPrerequisites(testCase.Depends);
        }
        catch (InvalidOperationException)
        {
            // A prerequisite that has not run makes this test fail; recording it keeps the tests after it from blaming "has not run" too.
            RecordStatus(testName, TestRunStatus.Failed, sourceFile: sourceFile);
            throw;
        }

        if (blocked is null) return false;

        var reason = blocked.Value.Status == TestRunStatus.Failed
            ? $"prerequisite '{blocked.Value.Name}' failed"
            : $"prerequisite '{blocked.Value.Name}' was skipped";
        SkipTest(testName, sourceFile, reason);
        return true;
    }

    private bool TrySkipForFilter(string testName, TestCase testCase, string? sourceFile)
    {
        if (!Excludes(testName, testCase)) return false;
        SkipTest(testName, sourceFile);
        return true;
    }

    // The line goes to the logger itself, not through BaseTest.Log, which a consumer may override.
    private void SkipTest(string testName, string? sourceFile, string? reason = null)
    {
        var message = reason is not null
            ? $"  ⏭  Skipping: {testName} ({reason})"
            : $"  ⏭  Skipping: {testName}";
        _logger?.Log(message);
        _console.Skipped(message);
        RecordStatus(testName, TestRunStatus.Skipped, sourceFile: sourceFile, reason: reason);
    }

    private async Task RunTest(string testName, TestCase testCase, string? sourceFile)
    {
        var sw         = Stopwatch.StartNew();
        var exchange   = new HttpExchange(_redactor);
        var delayAfter = TimeSpan.Zero;
        try
        {
            _console.Header(testName);

            var testProcessor = _context.ProcessorFactory?.GetTestProcessor(testName);
            TestCase resolvedCase;
            try
            {
                resolvedCase = VariableInjector.Inject(testCase, VariableStore.Instance, testName);
            }
            catch (UndefinedVariableException exception) when (testCase.Teardown)
            {
                // The test that should have created the data never extracted it: nothing to clean up, not a failure.
                SkipTest(testName, sourceFile, exception.Message);
                return;
            }

            ApplySuiteMatcherDefaults(resolvedCase.Api.Response);
            ValidateDefinition(resolvedCase.Api.Response, testName);
            var plan = ExecutionPlan.From(resolvedCase.Api, _context.HttpClient.Timeout);
            delayAfter = plan.DelayAfter;
            if (MockServer is null)
                MockResponseRules.RejectCallChecksWithoutAServer(resolvedCase.Mock, testName);
            else
                MockServer.Initialize(resolvedCase.Mock ?? new TestMock());
            testProcessor?.Before(resolvedCase.Api);

            await Task.Delay(plan.DelayBefore);
            var (response, actualBody) = await _attempts.Run(resolvedCase, testProcessor, plan, exchange);

            using (response)
                VariableExtractor.Extract(testName, response, actualBody,
                    resolvedCase.Api.Response.Extract, VariableStore.Instance);
            _save(_config.ApiResponseFolder, testName, actualBody);

            _console.Footer();
            RecordStatus(testName, TestRunStatus.Passed, sw.Elapsed, sourceFile);
        }
        catch (Exception)
        {
            _console.Failure(exchange);
            RecordStatus(testName, TestRunStatus.Failed, sw.Elapsed, sourceFile);
            throw;
        }
        finally
        {
            sw.Stop();
            _console.Flush();

            await Task.Delay(delayAfter);
        }
    }

    // Every mistake the expected response alone can show fails here, before the request, so it is never retried.
    private void ValidateDefinition(HttpTestResponse response, string testName)
    {
        ResponseVerifier.ValidateMatcher(response.Matcher, _config.CustomMatchers);
        MockResponseRules.RejectMockOnlyFields(response, testName);
        VariableExtractor.ValidatePaths(response.Extract);
    }

    // The suite's matcher defaults fill what the test did not set. This is the resolved copy of the test, so the
    // definition itself is never changed.
    private void ApplySuiteMatcherDefaults(HttpTestResponse response)
    {
        if (_config.MatcherMode is null && _config.MatcherArrayOrder is null) return;

        response.Matcher ??= new Matcher();
        response.Matcher.Mode       ??= _config.MatcherMode;
        response.Matcher.ArrayOrder ??= _config.MatcherArrayOrder;
    }

    private void RecordStatus(string testName, TestRunStatus status, TimeSpan? duration = null,
        string? sourceFile = null, string? reason = null)
    {
        TestDependencyStore.Instance.RecordStatus(testName, status);
        _context.ResultCollector?.Record(testName, status, duration, sourceFile, reason);
    }

    #endregion

    #region Response validation

    /// <summary>The library's own check of a response: throws one <see cref="ConfITAssertionException" /> listing every failure.</summary>
    internal void Verify(
        HttpResponseMessage response,
        JToken actualResponseBody,
        JToken? expectedResponseBody,
        TestApi testApi)
    {
        var failures = ResponseVerifier.Verify(
            ActualResponse.From(response, actualResponseBody),
            expectedResponseBody, testApi.Response, _config.CustomMatchers, _redactor.IsSecret);

        if (failures.Count > 0)
            throw new ConfITAssertionException(failures);
    }

    #endregion
}
