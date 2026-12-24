using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using ConfIT.Config;
using ConfIT.Contract;
using ConfIT.Model;
using ConfIT.Reader;
using ConfIT.Reporting;
using ConfIT.Runner.Http;
using ConfIT.Runner.Mock;

namespace ConfIT;

public abstract class BaseTest : IDisposable
{
    private readonly TestConsole  _console;
    private readonly TestPipeline _pipeline;
    private readonly SuiteConfig  _config;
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
        _console         = new TestConsole(() => ConsoleWriter);

        // The pipeline calls Verify and SaveApiResponse through this instance, so an override is the one that runs.
        _pipeline = new TestPipeline(context, logger, _console,
            (response, actualBody, expectedBody, api) =>
                // Verify's parameter predates nullable annotations and is kept as it is for overriders. An omitted
                // `body` reaches it as a null token (JTokenType.Null, as the test is copied through JSON), not a C# null,
                // and the library's own Verify reads that as "expect an empty body".
                Verify(response, actualBody, expectedBody!, api),
            (apiResponseFolder, testName, response) => SaveApiResponse(apiResponseFolder, testName, response));
        HttpMockServer = _pipeline.MockServer;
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
        _pipeline.Dispose();
    }

    #region Execute pipeline

    /// <exception cref="InvalidDataException">the test has no <c>api</c> block, or no <c>api.request</c> or <c>api.response</c></exception>
    protected virtual async Task Execute(string testName, JToken test, string? sourceFile = null)
    {
        var testCase = _pipeline.Read(testName, test, sourceFile);
        await Execute(testName, testCase, sourceFile);
    }

    protected virtual async Task Execute(string testName, TestCase testCase, string? sourceFile = null)
    {
        await _pipeline.Run(testName, testCase, sourceFile);
    }

    #endregion

    #region Response validation

    protected virtual void Verify(
        HttpResponseMessage response,
        JToken actualResponseBody,
        JToken expectedResponseBody,
        TestApi testApi)
    {
        _pipeline.Verify(response, actualResponseBody, expectedResponseBody, testApi);
    }

    protected bool ShouldSkipTheTest(string testName, TestCase testCase) =>
        _pipeline.Excludes(testName, testCase);

    #endregion

    #region Output

    /// <summary>The library no longer calls this; it is kept for subclasses that do.</summary>
    protected void Log(JToken actualBody, JToken? expectedBody, TestCase test) =>
        _console.Comparison(actualBody, expectedBody, test);

    protected virtual void Log(string msg)
    {
        TestOutputLogger?.Log(msg);
        Console.WriteLine(msg);
    }

    #endregion

    #region Persistence

    protected virtual void SaveApiResponse(string apiResponseFolder, string testName, JToken response) =>
        ApiResponseFile.Save(apiResponseFolder, testName, response);

    #endregion
}
