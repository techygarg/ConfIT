using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using ConfIT.Config;
using ConfIT.Contract;
using ConfIT.Extension;
using ConfIT.Matching;
using ConfIT.Model;
using ConfIT.Reporting;
using ConfIT.Runner;
using ConfIT.Runner.Http;
using ConfIT.Runner.Mock;
using ConfIT.Variable;
using ConfIT.Variable.Exception;
using static System.IO.Path;

namespace ConfIT;

public abstract class BaseTest : IDisposable
{
    private const string HeaderSep = "══════════════════════════════════════════════════════";
    private const string FooterSep = "──────────────────────────────────────────────────────";

    // Console is the single channel for structured test output (header, bodies, matchers).
    // ITestOutputHelper is intentionally NOT used for structured content — both xUnit's
    // failure reporter and MSBuild's error reporter replay it, causing visible duplication.
    // Output is buffered per-test and flushed atomically in Execute's finally block so
    // one test's console block never interleaves with the next test's.
    private static readonly TimeSpan MockLogSettleTime = TimeSpan.FromMilliseconds(300);
    private readonly List<string>         _consoleBuffer = new();
    private readonly TestResultCollector? _resultCollector;
    private readonly SuiteConfig          _config;
    private readonly HeaderRedactor       _redactor;       // the one rule for what the request block masks and a header failure may quote
    protected readonly ITestProcessorFactory? Factory;
    protected readonly TestFilter?            Filter;
    protected readonly TestHttpClient         HttpClient;
    protected readonly HttpMockServer?        HttpMockServer;
    protected readonly ITestOutputLogger?     TestOutputLogger;

    /// <summary>Where the buffered console lines are written; null means <see cref="Console.Out" />. A seam for tests.</summary>
    internal TextWriter? ConsoleWriter { get; set; }

    // Convenience accessor — preserved for subclass compatibility
    protected SuiteConfig Config => _config;

    protected BaseTest(TestSuiteContext context, ITestOutputLogger? logger = null)
    {
        _config          = context.Config;
        Factory          = context.ProcessorFactory;
        HttpClient       = context.HttpClient;
        TestOutputLogger = logger;
        Filter           = context.Filter;
        _resultCollector = context.ResultCollector;
        _redactor        = new HeaderRedactor(_config.RedactHeaders, HttpClient.AuthHeaderName);

        if (!string.IsNullOrWhiteSpace(_config.MockServerUrl))
            HttpMockServer = new HttpMockServer(_config.MockServerUrl, _config.EnableMockServerLogs);
    }

    // Legacy 6-param constructor — kept for backward compatibility with existing fixtures
    protected BaseTest(
        TestHttpClient            httpClient,
        SuiteConfig               config,
        ITestProcessorFactory?    factory,
        ITestOutputLogger?        testOutputLogger,
        TestFilter?               filter,
        TestResultCollector?      resultCollector = null)
        : this(new TestSuiteContext(httpClient, config, factory, filter, resultCollector), testOutputLogger)
    {
    }

    public virtual void Dispose()
    {
        HttpMockServer?.Dispose();
    }

    #region Execute pipeline

    /// <exception cref="InvalidDataException">the test has no <c>api</c> block, or no <c>api.request</c> or <c>api.response</c></exception>
    protected virtual async Task Execute(string testName, JToken test, string? sourceFile = null)
    {
        TestCase testCase;
        try
        {
            testCase = ResolveDefinition(testName, test);
        }
        catch (Exception)
        {
            // A test that cannot be read never reaches RunTest, so it is recorded as failed here: it gets a row in the
            // summary and a test that depends on it is skipped for that reason.
            RecordStatus(testName, TestRunStatus.Failed, sourceFile: sourceFile);
            throw;
        }

        await Execute(testName, testCase, sourceFile);
    }

    private TestCase ResolveDefinition(string testName, JToken test)
    {
        if (test is not JObject { } definition || definition["api"] is not JObject api)
            throw new InvalidDataException($"Test '{testName}' needs an 'api' block with its request and expected response");
        foreach (var part in new[] { "request", "response" })
            if (api[part] is not JObject)
                throw new InvalidDataException($"Test '{testName}' has no api.{part}; a test needs both a request and an expected response");

        try
        {
            return test.ToTestCase(_config.RequestBodyFolder, _config.ResponseBodyFolder);
        }
        catch (Newtonsoft.Json.JsonException exception) when (Reader.JsonText.KeyOf(exception) is { } key)
        {
            // Newtonsoft's line and position refer to a JSON copy of the file, not to the file, so only the key is kept.
            var reason = exception.Message.Split(" Path '")[0];
            throw new InvalidDataException($"Test '{testName}': {key} has the wrong type — {reason}", exception);
        }
    }

    protected virtual async Task Execute(string testName, TestCase testCase, string? sourceFile = null)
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
        if (!ShouldSkipTheTest(testName, testCase)) return false;
        SkipTest(testName, sourceFile);
        return true;
    }

    private void SkipTest(string testName, string? sourceFile, string? reason = null)
    {
        var message = reason is not null
            ? $"  ⏭  Skipping: {testName} ({reason})"
            : $"  ⏭  Skipping: {testName}";
        TestOutputLogger?.Log(message);
        _consoleBuffer.Add(TestColor.Subtle(message));
        RecordStatus(testName, TestRunStatus.Skipped, sourceFile: sourceFile, reason: reason);
    }

    private async Task RunTest(string testName, TestCase testCase, string? sourceFile)
    {
        var sw       = Stopwatch.StartNew();
        var exchange   = new HttpExchange(_redactor);
        var delayAfter = TimeSpan.Zero;
        try
        {
            LogHeader(testName);

            var testProcessor = Factory?.GetTestProcessor(testName);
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
            var plan = ExecutionPlan.From(resolvedCase.Api, HttpClient.Timeout);
            delayAfter = plan.DelayAfter;
            if (HttpMockServer is null)
                MockResponseRules.RejectCallChecksWithoutAServer(resolvedCase.Mock, testName);
            else
                HttpMockServer.Initialize(resolvedCase.Mock);
            testProcessor?.Before(resolvedCase.Api);

            await Task.Delay(plan.DelayBefore);
            var (response, actualBody) = await SendVerifyAndCheckMocks(resolvedCase, testProcessor, plan, exchange);

            using (response)
                VariableExtractor.Extract(testName, response, actualBody,
                    resolvedCase.Api.Response.Extract, VariableStore.Instance);
            SaveApiResponse(_config.ApiResponseFolder, testName, actualBody);

            _consoleBuffer.Add(TestColor.Subtle(FooterSep));
            _consoleBuffer.Add(string.Empty);
            RecordStatus(testName, TestRunStatus.Passed, sw.Elapsed, sourceFile);
        }
        catch (Exception)
        {
            _consoleBuffer.AddRange(FailureDiagnostics.Render(exchange));
            RecordStatus(testName, TestRunStatus.Failed, sw.Elapsed, sourceFile);
            throw;
        }
        finally
        {
            sw.Stop();
            // One write per test: Console.Out is synchronised, so a parallel test's block never interleaves with this one.
            if (_consoleBuffer.Count > 0)
                (ConsoleWriter ?? Console.Out).Write(string.Join(Environment.NewLine, _consoleBuffer) + Environment.NewLine);
            _consoleBuffer.Clear();

            await Task.Delay(delayAfter);
        }
    }

    // The mock server is judged once, after the last attempt: inside the loop a `verify` count would be met by retrying.
    // The response failures come first and the mock failures follow in the same exception, led by the attempt count
    // when the test was retried. Any other exception from the loop (a transport error, a timeout, a consumer's own
    // Verify) propagates unchanged: it must not be disguised.
    private async Task<(HttpResponseMessage Response, JToken Body)> SendVerifyAndCheckMocks(
        TestCase testCase, ITestProcessor? testProcessor, ExecutionPlan plan, HttpExchange exchange)
    {
        (HttpResponseMessage Response, JToken Body) sent = default;
        ConfITAssertionException? responseFailure        = null;
        try
        {
            sent = await SendUntilVerified(testCase, testProcessor, plan, exchange);
        }
        catch (ConfITAssertionException failure)
        {
            responseFailure = failure;
        }
        catch (Exception exception) when (plan.Attempts > 1 && !DefinitionError.IsMarked(exception))
        {
            _consoleBuffer.Add(TestColor.Error($"Failed after {plan.Attempts} attempts; the last attempt's error follows"));
            throw;
        }

        var mockFailures = HttpMockServer is null
            ? new List<string>()
            : (await HttpMockServer.VerifyAsync(MockLogSettleTime)).ToList();

        if (responseFailure is null)
        {
            if (mockFailures.Count == 0) return sent;

            sent.Response.Dispose();
            throw new ConfITAssertionException(mockFailures);
        }

        var failures = responseFailure.Failures.Concat(mockFailures).ToList();
        if (plan.Attempts > 1)
            throw new ConfITAssertionException(failures, plan.Attempts, responseFailure);
        throw mockFailures.Count == 0 ? responseFailure : new ConfITAssertionException(failures);
    }

    // Sends the request and verifies the response, again and again up to the plan's attempts. Anything that goes wrong
    // in an attempt that is not the last (a failed verification, a transport error, a timeout, whatever an overridden
    // Verify throws) ends it quietly and the next one starts after the interval, except a mistake in the test that only
    // a response could show (a DefinitionError), which ends the test at once. An earlier attempt is verified before
    // anything else, so one that fails logs nothing; the last keeps the order every test had before retries existed
    // (Log, After, then Verify), so a test without retry is unchanged. After runs once, for the attempt that ended the loop.
    private async Task<(HttpResponseMessage Response, JToken Body)> SendUntilVerified(
        TestCase testCase, ITestProcessor? testProcessor, ExecutionPlan plan, HttpExchange exchange)
    {
        var api          = testCase.Api;
        var expectedBody = api.Response.Body;

        for (var attempt = 1; ; attempt++)
        {
            var isLast = attempt == plan.Attempts;
            HttpResponseMessage? response = null;
            exchange.Reset();
            try
            {
                response       = await HttpClient.Execute(api, exchange, plan.Timeout);
                var actualBody = await ResponseBodyReader.Read(response);

                if (!isLast) Verify(response, actualBody, expectedBody, api);
                Log(actualBody, expectedBody, testCase);
                testProcessor?.After(api, actualBody);
                if (isLast) Verify(response, actualBody, expectedBody, api);

                return (response, actualBody);
            }
            catch (Exception exception)
            {
                response?.Dispose();    // a failed attempt's response is never used again; its connection goes back to the pool
                if (isLast || DefinitionError.IsMarked(exception)) throw;

                await Task.Delay(plan.Interval);
            }
        }
    }

    // Every mistake the expected response alone can show fails here, before the request, so it is never retried.
    private void ValidateDefinition(HttpTestResponse response, string testName)
    {
        var matcher = response.Matcher;
        MatchSettings.From(matcher);                                   // throws for a bad mode or arrayOrder
        SemanticMatcher.ValidateSpecs(matcher?.Semantic, _config.CustomMatchers);
        SemanticMatcher.ValidateSpecs(matcher?.Headers?.Semantic, _config.CustomMatchers);
        AssertionEvaluator.Validate(matcher?.Assert);
        PatternRules.Validate(matcher?.Pattern, "matcher.pattern");
        PatternRules.Validate(matcher?.Headers?.Pattern, "matcher.headers.pattern");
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
        _resultCollector?.Record(testName, status, duration, sourceFile, reason);
    }

    #endregion

    #region Response validation

    protected virtual void Verify(
        HttpResponseMessage response,
        JToken actualResponseBody,
        JToken expectedResponseBody,
        TestApi testApi)
    {
        var failures = ResponseVerifier.Verify(
            new ActualResponse((int)response.StatusCode, actualResponseBody, ResponseHeaders.From(response),
                ResponseBodyInfo.TextOf(actualResponseBody)),
            expectedResponseBody, testApi.Response, _config.CustomMatchers, _redactor.IsSecret);

        if (failures.Count > 0)
            throw new ConfITAssertionException(failures);
    }

    protected bool ShouldSkipTheTest(string testName, TestCase testCase)
    {
        if (Filter is null) return false;

        if (Filter.TestNames.Count > 0
            && !Filter.TestNames.Any(n =>
                n.Trim().Equals(testName.Trim(), StringComparison.InvariantCultureIgnoreCase)))
            return true;

        if (Filter.Tags.Count > 0)
            if (testCase.Tags is not { Count: > 0 }
                || !testCase.Tags.Select(s => s.Trim())
                    .Intersect(Filter.Tags.Select(s => s.Trim()), StringComparer.InvariantCultureIgnoreCase)
                    .Any())
                return true;

        return false;
    }

    #endregion

    #region Output

    protected void Log(JToken actualBody, JToken? expectedBody, TestCase test)
    {
        var matcher = test.Api.Response.Matcher;

        _consoleBuffer.Add($"{TestColor.Info("Actual:")}   {actualBody}");
        _consoleBuffer.Add(string.Empty);
        _consoleBuffer.Add($"{TestColor.Expected("Expected:")} {expectedBody}");
        if (matcher?.Semantic?.Count > 0)
            _consoleBuffer.Add(TestColor.Subtle($"Semantic: {matcher.Semantic.DictionaryToString()}"));
        if (matcher?.Pattern?.Count > 0)
            _consoleBuffer.Add(TestColor.Subtle($"Pattern:  {matcher.Pattern.DictionaryToString()}"));
        if (matcher?.Ignore?.Count > 0)
            _consoleBuffer.Add(TestColor.Subtle($"Ignore:   {matcher.Ignore.ListToString()}"));
        if (test.Tags?.Count > 0)
            _consoleBuffer.Add(TestColor.Subtle($"Tags:     {test.Tags.ListToString()}"));
        _consoleBuffer.Add(string.Empty);
    }

    protected virtual void Log(string msg)
    {
        TestOutputLogger?.Log(msg);
        Console.WriteLine(msg);
    }

    private void LogHeader(string testName)
    {
        _consoleBuffer.Add(TestColor.Structure(HeaderSep));
        _consoleBuffer.Add($"  {TestColor.Structure("▶")}  {TestColor.Emphasis(testName)}");
        _consoleBuffer.Add(TestColor.Structure(HeaderSep));
        _consoleBuffer.Add(string.Empty);
    }

    #endregion

    #region Persistence

    protected virtual void SaveApiResponse(string apiResponseFolder, string testName, JToken response)
    {
        if (string.IsNullOrWhiteSpace(apiResponseFolder)) return;
        var info = ResponseBodyInfo.Of(response);
        if (info is { Kind: ResponseBodyKind.Empty }) return;

        // Text and XML are saved as the raw text they arrived as; everything else as JSON, as before.
        var (extension, content) = info?.Kind switch
        {
            ResponseBodyKind.Text => ("txt", info.Text),
            ResponseBodyKind.Xml  => ("xml", info.Text),
            _                     => ("json", response.ToString())
        };
        File.WriteAllText($"{GetFullPath(apiResponseFolder)}/{testName.ToLowerInvariant()}.{extension}", content);
    }

    #endregion
}
