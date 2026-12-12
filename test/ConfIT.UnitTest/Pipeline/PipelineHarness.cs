using ConfIT.Config;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     Runs a test definition (YAML or JSON text, shaped like one test of a test file) through the real
///     <see cref="BaseTest" /> pipeline — injection, request, response reading, verification, extraction,
///     persistence — against a <see cref="StubHandler" />, and returns a <see cref="PipelineOutcome" /> instead
///     of throwing, so negative paths assert on the failure message. Every run renames the test with a GUID
///     suffix because the variable and dependency stores are process-wide singletons keyed by test name (a
///     variable's short name is shared too, so give extracted variables names no other test uses). Give it a
///     responder instead of one response to answer per call: a sequence, a delay, or a transport fault by throwing.
///     Extension point: <see cref="BuildContext" /> assembles the <see cref="TestSuiteContext" />. A real WireMock
///     is attached by setting <c>MockServerUrl</c> in the <c>configure</c> callback (start one on
///     <c>TestPort.GetFree()</c>); a result collector or filter is added to the context built there.
/// </summary>
internal sealed class PipelineHarness : BaseTest
{
    internal const string BaseUrl = "http://pipeline.test";

    private readonly StubHandler _stub;

    public PipelineHarness(
        StubResponse           response,
        Action<SuiteConfig>?   configure     = null,
        ITestProcessorFactory? processors    = null,
        IAuthTokenProvider?    tokenProvider = null,
        TestFilter?            filter        = null)
        : this(new StubHandler(response), configure, processors, tokenProvider, filter, new CapturingLogger())
    {
    }

    /// <summary>A responder chooses the answer per call — see <see cref="StubHandler" />.</summary>
    public PipelineHarness(
        Func<CapturedRequest, Task<StubResponse>> respond,
        Action<SuiteConfig>?                      configure     = null,
        ITestProcessorFactory?                    processors    = null,
        IAuthTokenProvider?                       tokenProvider = null,
        TestFilter?                               filter        = null)
        : this(new StubHandler(respond), configure, processors, tokenProvider, filter, new CapturingLogger())
    {
    }

    private PipelineHarness(
        StubHandler stub, Action<SuiteConfig>? configure, ITestProcessorFactory? processors,
        IAuthTokenProvider? tokenProvider, TestFilter? filter, CapturingLogger logger)
        : base(BuildContext(stub, configure, processors, tokenProvider, filter), logger)
    {
        _stub         = stub;
        Logged        = logger.Lines;
        ConsoleWriter = Output;
    }

    /// <summary>What the run logged to the test output logger: the skip messages, with their reasons.</summary>
    public IReadOnlyList<string> Logged { get; }

    private sealed class CapturingLogger : ITestOutputLogger
    {
        public List<string> Lines { get; } = new();

        public void Log(string msg) => Lines.Add(msg);
    }

    /// <summary>Everything the run would have written to the console, in order.</summary>
    public StringWriter Output { get; } = new();

    public IReadOnlyList<CapturedRequest> Requests => _stub.Requests;

    public int CallCount => _stub.CallCount;

    public async Task<PipelineOutcome> Run(string testDefinition)
    {
        var (name, test) = ParseSingleTest(testDefinition);
        var uniqueName   = $"{name}_{Guid.NewGuid():N}";

        try
        {
            await Execute(uniqueName, test);
            return new PipelineOutcome(uniqueName, null);
        }
        catch (Exception exception)
        {
            return new PipelineOutcome(uniqueName, exception);
        }
    }

    public override void Dispose()
    {
        HttpClient.Dispose();
        base.Dispose();
    }

    private static TestSuiteContext BuildContext(
        StubHandler stub, Action<SuiteConfig>? configure, ITestProcessorFactory? processors,
        IAuthTokenProvider? tokenProvider, TestFilter? filter)
    {
        var config = new SuiteConfig();
        configure?.Invoke(config);

        var client = new TestHttpClient(new System.Net.Http.HttpClient(stub) { BaseAddress = new Uri(BaseUrl) }, tokenProvider);
        return new TestSuiteContext(client, config, ProcessorFactory: processors, Filter: filter);
    }

    private static (string Name, JToken Test) ParseSingleTest(string testDefinition)
    {
        var file = testDefinition.TrimStart().StartsWith('{')
            ? JsonText.ParseObject(testDefinition)
            : YamlConverter.ToJObject(testDefinition);

        var tests = file.Properties().ToList();
        if (tests.Count != 1)
            throw new ArgumentException(
                $"A pipeline run takes exactly one test, but the definition holds {tests.Count}.",
                nameof(testDefinition));

        return (tests[0].Name, tests[0].Value);
    }
}

/// <summary>How a run ended. <see cref="TestName" /> is the generated name the variable store knows the test by.</summary>
internal sealed record PipelineOutcome(string TestName, Exception? Exception)
{
    public bool Passed => Exception is null;

    public string Message => Exception?.Message ?? string.Empty;

    /// <summary>A variable the test extracted, read from the process-wide store under the generated test name.</summary>
    public JToken Extracted(string variableName) => VariableStore.Instance.Resolve(TestName, variableName);
}
