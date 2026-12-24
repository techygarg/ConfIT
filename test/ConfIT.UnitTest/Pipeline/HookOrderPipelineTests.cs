using System.Net.Sockets;
using ConfIT.Config;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     The order in which a test calls what a consumer plugs in — <c>Before</c>, <c>After</c>, an overridden
///     <c>Verify</c>, <c>SaveApiResponse</c>, the <c>Execute</c> overloads — and what each one sees and throws. A
///     consumer's subclass depends on all of it, so it is pinned here: <c>BaseTest</c> hands the work to
///     <c>TestPipeline</c>, and each override must still be the one that is reached.
/// </summary>
public class HookOrderPipelineTests
{
    private static readonly AsyncLocal<string?> Ambient = new();

    private const string Retry2 = """ "retry": { "attempts": 2, "intervalMs": 1 }, """;

    private static JToken Definition(string apiExtras = "", string expectedName = "alice") => JToken.Parse($$"""
        { "api": { {{apiExtras}}
                   "request": { "method": "GET", "path": "/api/thing" },
                   "response": { "statusCode": 200, "body": { "name": "{{expectedName}}" } } } }
        """);

    private static StubResponse Named(string name) => new(HttpStatusCode.OK, $$"""{ "name": "{{name}}" }""");

    /// <summary>The hooks a consumer registers: records the call, and may edit the body it is handed.</summary>
    private sealed class Hooks(List<string> events) : ITestProcessor, ITestProcessorFactory
    {
        public Action<JToken> EditInAfter { get; set; } = _ => { };
        public Action OnBefore { get; set; } = () => { };

        public void Before(TestApi testApi)
        {
            events.Add("Before");
            OnBefore();
        }

        public void After(TestApi testApi, JToken actualResponse)
        {
            events.Add("After");
            EditInAfter(actualResponse);
        }

        public ITestProcessor GetTestProcessor(string testName) => this;
    }

    /// <summary>A consumer's subclass: overrides <c>Verify</c>, <c>SaveApiResponse</c> and the <c>TestCase</c> overload of <c>Execute</c>.</summary>
    private sealed class Probe : BaseTest
    {
        private readonly List<string> _events;

        public Probe(StubHandler stub, List<string> events, Hooks? hooks = null, IAuthTokenProvider? tokenProvider = null,
            Action<SuiteConfig>? configure = null)
            : base(Context(stub, hooks, tokenProvider, configure))
        {
            _events       = events;
            ConsoleWriter = Output;
        }

        public StringWriter Output { get; } = new();
        public List<JToken> BodiesSeenByVerify { get; } = new();
        public TestCase? ReachedWith { get; private set; }
        public Exception? ThrowFromVerify { get; set; }

        private static TestSuiteContext Context(
            StubHandler stub, Hooks? hooks, IAuthTokenProvider? tokenProvider, Action<SuiteConfig>? configure)
        {
            var config = new SuiteConfig();
            configure?.Invoke(config);
            var client = new TestHttpClient(new System.Net.Http.HttpClient(stub) { BaseAddress = new Uri("http://hooks.test") }, tokenProvider);
            return new TestSuiteContext(client, config, ProcessorFactory: hooks);
        }

        protected override void Verify(
            HttpResponseMessage response, JToken actualResponseBody, JToken expectedResponseBody, TestApi testApi)
        {
            _events.Add("Verify");
            BodiesSeenByVerify.Add(actualResponseBody.DeepClone());
            if (ThrowFromVerify is not null) throw ThrowFromVerify;

            base.Verify(response, actualResponseBody, expectedResponseBody, testApi);
        }

        protected override void SaveApiResponse(string apiResponseFolder, string testName, JToken response)
        {
            _events.Add("Save");
            base.SaveApiResponse(apiResponseFolder, testName, response);
        }

        protected override Task Execute(string testName, TestCase testCase, string? sourceFile = null)
        {
            _events.Add("Execute(TestCase)");
            ReachedWith = testCase;
            return base.Execute(testName, testCase, sourceFile);
        }

        public Task Run(JToken test) => Execute($"Hooks_{Guid.NewGuid():N}", test);
    }

    private sealed class FailingHeaderKey : IAuthTokenProvider
    {
        public string HeaderKey() => throw new InvalidOperationException("no header key");
        public string Token() => "token";
    }

    #region Order of the hooks

    [Fact]
    public async Task Execute_SingleAttempt_CallsBeforeAfterVerifyThenSave()
    {
        // Given
        var events = new List<string>();
        using var test = new Probe(new StubHandler(Named("alice")), events, new Hooks(events));

        // When
        await test.Run(Definition());

        // Then
        events.Should().Equal("Execute(TestCase)", "Before", "After", "Verify", "Save");
    }

    [Fact]
    public async Task Execute_LastAttemptWhereAfterEditsTheBody_PrintsTheOriginalAndVerifyReadsTheEdit()
    {
        // Given
        var events     = new List<string>();
        var hooks      = new Hooks(events) { EditInAfter = body => body["name"] = "edited" };
        using var test = new Probe(new StubHandler(Named("alice")), events, hooks);

        // When
        await test.Run(Definition(expectedName: "edited"));

        // Then
        var printed = test.Output.ToString();
        var actual  = printed[..printed.IndexOf(TestColor.Expected("Expected:"), StringComparison.Ordinal)];
        actual.Should().Contain("alice").And.NotContain("edited");
        test.BodiesSeenByVerify.Should().ContainSingle().Which["name"]!.Value<string>().Should().Be("edited");
    }

    [Fact]
    public async Task Execute_EarlierAttemptThatPasses_VerifiesBeforeAfterRuns()
    {
        // Given
        var events     = new List<string>();
        var hooks      = new Hooks(events) { EditInAfter = body => body["name"] = "edited" };
        using var test = new Probe(new StubHandler(Named("alice")), events, hooks);

        // When
        await test.Run(Definition(Retry2));

        // Then
        events.Should().Equal("Execute(TestCase)", "Before", "Verify", "After", "Save");
        test.BodiesSeenByVerify.Should().ContainSingle().Which["name"]!.Value<string>().Should().Be("alice");
    }

    [Fact]
    public async Task Execute_EarlierAttemptThatFails_PrintsNothingAndTheLastAttemptKeepsLogAfterVerify()
    {
        // Given
        var events     = new List<string>();
        var answers    = new Queue<StubResponse>([Named("bob"), Named("alice")]);
        using var test = new Probe(new StubHandler(_ => Task.FromResult(answers.Dequeue())), events, new Hooks(events));

        // When
        await test.Run(Definition(Retry2));

        // Then
        events.Should().Equal("Execute(TestCase)", "Before", "Verify", "After", "Verify", "Save");
        test.Output.ToString().Split(TestColor.Info("Actual:")).Should().HaveCount(2);   // one block printed, for the last attempt
    }

    #endregion

    #region Execute overloads

    [Fact]
    public async Task Execute_TokenOverload_ReachesTheOverriddenTestCaseOverloadWithTheResolvedTest()
    {
        // Given
        var events     = new List<string>();
        using var test = new Probe(new StubHandler(Named("alice")), events);

        // When
        await test.Run(Definition());

        // Then
        events.Should().ContainSingle(entry => entry == "Execute(TestCase)");
        test.ReachedWith!.Api.Request.Path.Should().Be("/api/thing");
    }

    #endregion

    #region What the consumer's code sees and throws

    [Fact]
    public async Task Execute_VerifyOverrideThrowsItsOwnException_TheSameInstanceArrives()
    {
        // Given
        var thrown     = new InvalidOperationException("from the consumer's Verify");
        using var test = new Probe(new StubHandler(Named("alice")), new List<string>()) { ThrowFromVerify = thrown };

        // When
        var act = () => test.Run(Definition());

        // Then
        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(thrown);
    }

    [Fact]
    public async Task Execute_VerifyOverrideThrowsItsOwnExceptionOnTheLastAttempt_TheSameInstanceArrives()
    {
        // Given
        var thrown     = new InvalidOperationException("from the consumer's Verify");
        using var test = new Probe(new StubHandler(Named("alice")), new List<string>()) { ThrowFromVerify = thrown };

        // When
        var act = () => test.Run(Definition(Retry2));

        // Then
        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(thrown);
    }

    [Fact]
    public async Task Execute_VerifyOverrideThrowsAnAssertionExceptionWithoutRetry_TheSameInstanceArrives()
    {
        // Given
        var thrown     = new ConfITAssertionException(["the consumer's own failure"]);
        using var test = new Probe(new StubHandler(Named("alice")), new List<string>()) { ThrowFromVerify = thrown };

        // When
        var act = () => test.Run(Definition());

        // Then
        (await act.Should().ThrowAsync<ConfITAssertionException>()).Which.Should().BeSameAs(thrown);
    }

    [Fact]
    public async Task Execute_AsyncLocalSetInBefore_IsVisibleWhenTheRequestIsSent()
    {
        // Given
        string? seenByTheService = null;
        var stub = new StubHandler(_ =>
        {
            seenByTheService = Ambient.Value;
            return Task.FromResult(Named("alice"));
        });
        var events     = new List<string>();
        var hooks      = new Hooks(events) { OnBefore = () => Ambient.Value = "set in Before" };
        using var test = new Probe(stub, events, hooks);

        // When
        await test.Run(Definition());

        // Then
        seenByTheService.Should().Be("set in Before");
    }

    #endregion

    #region Construction

    [Fact]
    public void Constructor_AuthProviderWhoseHeaderKeyThrows_LeavesTheMockPortFree()
    {
        // Given
        var port = TestPort.GetFree();

        // When
        var act = () => new Probe(new StubHandler(Named("alice")), new List<string>(), tokenProvider: new FailingHeaderKey(),
            configure: config => config.MockServerUrl = $"http://localhost:{port}");

        // Then
        act.Should().Throw<InvalidOperationException>().WithMessage("no header key");
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
    }

    #endregion
}
