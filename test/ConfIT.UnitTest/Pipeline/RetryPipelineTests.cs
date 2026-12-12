using System.Diagnostics;
using System.IO;
using ConfIT.Config;
using ConfIT.Contract;
using ConfIT.Model;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     <c>api.retry</c>, the delays and <c>api.request.timeoutMs</c> through the real pipeline. The stub answers from a
///     counter, so "done on the third read" is deterministic; timings are asserted as lower bounds, or as a wide gap
///     between two instants, never as a tight upper bound.
/// </summary>
public class RetryPipelineTests
{
    private const string Retry5 = """ "retry": { "attempts": 5, "intervalMs": 10 }, """;

    private static string Definition(string apiExtras = "", string requestExtras = "", string responseExtras = "",
        string expectedBody = """{ "status": "done" }""", int status = 200) => $$"""
        { "Poll": { "api": {
            {{apiExtras}}
            "request": { "method": "GET", "path": "/api/job"{{requestExtras}} },
            "response": { "statusCode": {{status}}, "body": {{expectedBody}}, "matcher": { "mode": "subset" }{{responseExtras}} } } } }
        """;

    // Pending until the nth read, then done; every body carries the read count.
    private static Func<CapturedRequest, Task<StubResponse>> DoneOnRead(int doneOn)
    {
        var reads = 0;
        return _ =>
        {
            var read   = Interlocked.Increment(ref reads);
            var status = read >= doneOn ? "done" : "pending";
            return Task.FromResult(new StubResponse(HttpStatusCode.OK, $$"""{ "status": "{{status}}", "reads": {{read}} }"""));
        };
    }

    private sealed class RecordingProcessor : ITestProcessor, ITestProcessorFactory
    {
        public int BeforeCalls { get; private set; }
        public List<JToken> AfterBodies { get; } = new();

        public void Before(TestApi testApi) => BeforeCalls++;
        public void After(TestApi testApi, JToken actualResponse) => AfterBodies.Add(actualResponse.DeepClone());
        public ITestProcessor GetTestProcessor(string testName) => this;
    }

    #region Polling until the response settles

    [Fact]
    public async Task Run_PendingTwiceThenDone_SendsExactlyThreeRequestsAndPasses()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(3));

        // When
        var outcome = await harness.Run(Definition(Retry5));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.CallCount.Should().Be(3);
    }

    [Fact]
    public async Task Run_PassesOnTheThirdAttempt_ExtractsOnceFromTheThirdResponse()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(3));
        var name          = $"reads{Guid.NewGuid():N}";

        // When
        var outcome = await harness.Run(Definition(Retry5, responseExtras: $$""", "extract": { "{{name}}": "$.body.reads" }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        outcome.Extracted(name).Value<int>().Should().Be(3);
    }

    [Fact]
    public async Task Run_PassesOnTheThirdAttempt_CallsBeforeOnceAndAfterOnceWithTheThirdResponse()
    {
        // Given
        var processor     = new RecordingProcessor();
        using var harness = new PipelineHarness(DoneOnRead(3), processors: processor);

        // When
        var outcome = await harness.Run(Definition(Retry5));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        processor.BeforeCalls.Should().Be(1);
        processor.AfterBodies.Should().ContainSingle().Which["reads"]!.Value<int>().Should().Be(3);
    }

    [Fact]
    public async Task Run_PassesOnTheThirdAttempt_SavesTheThirdResponse()
    {
        // Given
        using var folder  = new TempDirectory();
        using var harness = new PipelineHarness(DoneOnRead(3), configure: config => config.ApiResponseFolder = folder.FullPath);

        // When
        var outcome = await harness.Run(Definition(Retry5));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var saved = Directory.GetFiles(folder.FullPath).Should().ContainSingle().Subject;
        JObject.Parse(File.ReadAllText(saved))["reads"]!.Value<int>().Should().Be(3);
    }

    [Fact]
    public async Task Run_PassesOnTheThirdAttempt_ADependentTestSeesOnlyTheFinalResultAndRuns()
    {
        // Given — two failed attempts came first; the dependent must not see them
        using var harness = new PipelineHarness(DoneOnRead(3));
        var polled        = await harness.Run(Definition(Retry5));

        // When
        var dependent = await harness.Run($$"""
            { "Next": { "depends": ["{{polled.TestName}}"], "api": {
                "request": { "method": "GET", "path": "/api/job" },
                "response": { "statusCode": 200, "body": { "status": "done" }, "matcher": { "mode": "subset" } } } } }
            """);

        // Then
        polled.Passed.Should().BeTrue(polled.Message);
        dependent.Passed.Should().BeTrue(dependent.Message);
        harness.Logged.Should().BeEmpty();                  // nothing was skipped
        harness.CallCount.Should().Be(4);
    }

    [Fact]
    public async Task Run_AnAssertionIsThePollCondition_RetriesUntilItHolds()
    {
        // Given — the expected body names no field: the assertion alone decides when the job is done
        using var harness = new PipelineHarness(DoneOnRead(3));

        // When
        var outcome = await harness.Run("""
            { "Poll": { "api": { "retry": { "attempts": 5, "intervalMs": 10 },
                "request": { "method": "GET", "path": "/api/job" },
                "response": { "statusCode": 200, "body": {},
                    "matcher": { "mode": "subset", "assert": [ { "path": "$.body.reads", "gte": 3 } ] } } } } }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.CallCount.Should().Be(3);
    }

    #endregion

    #region Attempts run out

    [Fact]
    public async Task Run_NeverSatisfied_FailsAfterThreeRequestsNamingTheCountAndTheLastMismatch()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(100));

        // When
        var outcome = await harness.Run(Definition(""" "retry": { "attempts": 3, "intervalMs": 10 }, """));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>()
            .Which.InnerException.Should().BeOfType<ConfITAssertionException>();       // the last attempt's own failure
        outcome.Message.Should().Contain("Failed after 3 attempts").And.Contain("pending").And.Contain("done");
        harness.CallCount.Should().Be(3);
    }

    [Fact]
    public async Task Run_EveryAttemptFailsWithATransportError_KeepsTheExceptionTypeAndSaysHowManyWereMade()
    {
        // Given
        using var harness = new PipelineHarness(_ => throw new HttpRequestException("connection refused"));

        // When
        var outcome = await harness.Run(Definition(""" "retry": { "attempts": 3, "intervalMs": 0 }, """));

        // Then
        outcome.Exception.Should().BeOfType<HttpRequestException>().Which.Message.Should().Be("connection refused");
        harness.CallCount.Should().Be(3);
        harness.Output.ToString().Should().Contain("Failed after 3 attempts");
    }

    [Fact]
    public async Task Run_OneAttempt_IsIdenticalToATestWithoutRetry()
    {
        // Given
        using var withOne    = new PipelineHarness(DoneOnRead(100));
        using var withNone   = new PipelineHarness(DoneOnRead(100));

        // When
        var one  = await withOne.Run(Definition(""" "retry": { "attempts": 1 }, """));
        var none = await withNone.Run(Definition());

        // Then
        withOne.CallCount.Should().Be(1);
        withNone.CallCount.Should().Be(1);
        one.Message.Should().NotContain("Failed after");
        one.Message.Should().Be(none.Message);
    }

    [Fact]
    public async Task Run_AttemptsUsedUp_DoesNotExtractAndADependentTestIsSkipped()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(100));
        var name          = $"neverSet{Guid.NewGuid():N}";
        var failed        = await harness.Run(Definition(""" "retry": { "attempts": 2, "intervalMs": 0 }, """,
            responseExtras: $$""", "extract": { "{{name}}": "$.body.reads" }"""));

        // When
        var act = () => failed.Extracted(name);
        var dependent = await harness.Run($$"""
            { "After": { "depends": ["{{failed.TestName}}"], "api": {
                "request": { "method": "GET", "path": "/api/other" },
                "response": { "statusCode": 200, "body": {} } } } }
            """);

        // Then
        failed.Passed.Should().BeFalse();
        act.Should().Throw<Exception>();
        dependent.Passed.Should().BeTrue(dependent.Message);
        harness.CallCount.Should().Be(2);                   // the dependent never sent a request
        harness.Logged.Last().Should().Contain("prerequisite").And.Contain(failed.TestName);
    }

    [Fact]
    public async Task Run_FinalAttemptGetsNoResponse_TheReportDoesNotShowTheEarlierAttemptsResponse()
    {
        // Given — the first attempt is answered (503, with a header); the last one fails before any response
        var reads = 0;
        using var harness = new PipelineHarness(_ => Interlocked.Increment(ref reads) == 1
            ? Task.FromResult(new StubResponse(HttpStatusCode.ServiceUnavailable, "{}",
                Headers: new Dictionary<string, string> { ["X-Attempt"] = "first-attempt" }))
            : throw new HttpRequestException("connection reset"));

        // When
        var outcome = await harness.Run(Definition(""" "retry": { "attempts": 2, "intervalMs": 0 }, """));

        // Then
        outcome.Exception.Should().BeOfType<HttpRequestException>();
        // "503" alone would also match the random digits of a test name or a duration, so name the reason phrase.
        harness.Output.ToString().Should().NotContain("503 Service Unavailable").And.NotContain("first-attempt");
    }

    [Fact]
    public async Task Run_NonFinalAttemptFailsWithAnOverriddenVerifyException_IsRetriedToo()
    {
        // Given — a consumer's own Verify that throws its own exception type until the third call
        var stub   = new StubHandler(DoneOnRead(1));
        var client = new TestHttpClient(new System.Net.Http.HttpClient(stub) { BaseAddress = new Uri("http://retry.test") });
        var test   = new ThrowingVerifyTest(new TestSuiteContext(client, new SuiteConfig()), failuresBeforeSuccess: 2);

        // When
        await test.Run($"OwnVerify{Guid.NewGuid():N}", JToken.Parse(Definition(Retry5)).First!.First!);

        // Then
        stub.CallCount.Should().Be(3);
        test.VerifyCalls.Should().Be(3);
    }

    private sealed class ThrowingVerifyTest(TestSuiteContext context, int failuresBeforeSuccess) : BaseTest(context)
    {
        public int VerifyCalls { get; private set; }

        protected override void Verify(
            HttpResponseMessage response, JToken actualResponseBody, JToken expectedResponseBody, TestApi testApi)
        {
            if (++VerifyCalls <= failuresBeforeSuccess)
                throw new InvalidOperationException("the consumer's own assertion failed");
        }

        public Task Run(string name, JToken test) => Execute(name, test);

        public override void Dispose() => base.Dispose();
    }

    #endregion

    #region Definition errors

    [Fact]
    public async Task Run_RetriedTestUsesAnUndefinedVariable_FailsOnceAndSendsNothing()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(1));
        var missing       = $"undefinedVar{Guid.NewGuid():N}";

        // When
        var header  = ", \"headers\": { \"X-Id\": \"{{" + missing + "}}\" }";
        var outcome = await harness.Run(Definition(Retry5, requestExtras: header));

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain(missing);
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_RetriedTestNamesAnUnknownSemanticMatcher_FailsOnceAndSendsNothing()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(1));

        // When
        var outcome = await harness.Run("""
            { "Poll": { "api": { "retry": { "attempts": 5, "intervalMs": 10 },
                "request": { "method": "GET", "path": "/api/job" },
                "response": { "statusCode": 200, "body": {}, "matcher": { "semantic": { "status": "isNotAThing" } } } } } }
            """);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("isNotAThing");
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_RetriedTestUsesAnUnsupportedHttpMethod_FailsOnceAndSendsNothing()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(1));

        // When
        var outcome = await harness.Run(Definition(Retry5).Replace("\"GET\"", "\"TRACE\""));

        // Then
        outcome.Exception.Should().BeOfType<NotSupportedException>();
        harness.CallCount.Should().Be(0);
    }

    // Only a response can show that a path selects several values, so this one is raised while verifying: the first
    // attempt that sees it ends the test, instead of waiting out every interval for an error that will not change.
    [Fact]
    public async Task Run_RetriedAssertionPathSelectsSeveralValuesWithoutEach_FailsOnTheFirstAttempt()
    {
        // Given
        using var harness = new PipelineHarness(
            _ => Task.FromResult(new StubResponse(HttpStatusCode.OK, """{ "items": [ { "age": 1 }, { "age": 2 } ] }""")));

        // When
        var outcome = await harness.Run("""
            { "Poll": { "api": { "retry": { "attempts": 5, "intervalMs": 10 },
                "request": { "method": "GET", "path": "/api/job" },
                "response": { "statusCode": 200, "body": {}, "matcher": { "mode": "subset",
                    "assert": [ { "path": "$.body.items[*].age", "gt": 0 } ] } } } } }
            """);

        // Then
        outcome.Exception.Should().BeAssignableTo<InvalidOperationException>();
        outcome.Message.Should().Contain("selected 2 values").And.NotContain("Failed after");
        harness.CallCount.Should().Be(1);
    }

    [Theory]
    [InlineData(""" "pattern": { "status": "[" } """, "matcher.pattern 'status'")]
    [InlineData(""" "headers": { "pattern": { "Location": "(" } } """, "matcher.headers.pattern 'Location'")]
    public async Task Run_RetriedTestHasAnInvalidPattern_FailsNamingTheKeyBeforeAnyRequest(string matcher, string expectedMessage)
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(1));

        // When
        var outcome = await harness.Run($$"""
            { "Poll": { "api": { "retry": { "attempts": 5, "intervalMs": 10 },
                "request": { "method": "GET", "path": "/api/job" },
                "response": { "statusCode": 200, "body": {}, "matcher": { "mode": "subset", {{matcher}} } } } } }
            """);

        // Then
        outcome.Exception.Should().BeOfType<ArgumentException>().Which.Message
            .Should().Contain(expectedMessage).And.Contain("is not a valid regular expression");
        harness.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData(""" "retry": { "attempts": 0 }, """, "api.retry.attempts must be at least 1, got 0")]
    [InlineData(""" "retry": { "intervalMs": 10 }, """, "api.retry.attempts is required")]
    [InlineData(""" "retry": { "attempts": 2, "intervalMs": -1 }, """, "api.retry.intervalMs must be 0 or more, got -1")]
    [InlineData(""" "delayBeforeMs": -1, """, "api.delayBeforeMs must be 0 or more, got -1")]
    [InlineData(""" "delayAfterMs": -1, """, "api.delayAfterMs must be 0 or more, got -1")]
    public async Task Run_PacingValueMissingOrBelowItsMinimum_FailsNamingTheKeyBeforeAnyRequest(string apiExtras, string expectedMessage)
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(1));

        // When
        var outcome = await harness.Run(Definition(apiExtras));

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>().Which.Message.Should().Contain(expectedMessage);
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_TimeoutLargerThanTheHttpClientsOwn_FailsNamingBothValuesBeforeAnyRequest()
    {
        // Given — the harness's HttpClient keeps the default 100 s timeout
        using var harness = new PipelineHarness(DoneOnRead(1));

        // When
        var outcome = await harness.Run(Definition(requestExtras: """, "timeoutMs": 200000"""));

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>()
            .Which.Message.Should().Contain("200000").And.Contain("100000");
        harness.CallCount.Should().Be(0);
    }

    #endregion

    #region Per-attempt timeout

    private static async Task<StubResponse> Slow(TimeSpan delay, StubResponse answer)
    {
        await Task.Delay(delay);
        return answer;
    }

    [Fact]
    public async Task Run_EndpointSlowerThanTimeoutMs_FailsNamingTheLimitBeforeTheEndpointAnswers()
    {
        // Given
        using var harness = new PipelineHarness(_ => Slow(TimeSpan.FromSeconds(5), new StubResponse(HttpStatusCode.OK, "{}")));
        var clock         = Stopwatch.StartNew();

        // When
        var outcome = await harness.Run(Definition(requestExtras: """, "timeoutMs": 300"""));

        // Then
        outcome.Exception.Should().BeOfType<TimeoutException>().Which.Message.Should().Contain("300 ms").And.Contain("api.request.timeoutMs");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Run_SlowFirstThenFastWithRetry_PassesOnTheSecondAttempt()
    {
        // Given
        var reads = 0;
        using var harness = new PipelineHarness(_ => Interlocked.Increment(ref reads) == 1
            ? Slow(TimeSpan.FromSeconds(5), new StubResponse(HttpStatusCode.OK, """{ "status": "done" }"""))
            : Task.FromResult(new StubResponse(HttpStatusCode.OK, """{ "status": "done" }""")));

        // When
        var outcome = await harness.Run(Definition(""" "retry": { "attempts": 2, "intervalMs": 0 }, """,
            requestExtras: """, "timeoutMs": 300"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.CallCount.Should().Be(2);
    }

    [Fact]
    public async Task Run_EndpointFasterThanTimeoutMs_Passes()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(1));

        // When
        var outcome = await harness.Run(Definition(requestExtras: """, "timeoutMs": 5000"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    #endregion

    #region Delays

    // The instant each request reaches the service, so a test can compare it with when the run started.
    private static (Func<CapturedRequest, Task<StubResponse>> Respond, List<long> Instants) Timestamping(Func<CapturedRequest, Task<StubResponse>> inner)
    {
        var instants = new List<long>();
        return (request =>
        {
            lock (instants) instants.Add(Stopwatch.GetTimestamp());
            return inner(request);
        }, instants);
    }

    [Fact]
    public async Task Run_DelayBeforeMs_SendsTheRequestNoEarlierThanTheDelayAfterTheTestStarted()
    {
        // Given
        var (respond, instants) = Timestamping(DoneOnRead(1));
        using var harness       = new PipelineHarness(respond);
        var started             = Stopwatch.GetTimestamp();

        // When
        var outcome = await harness.Run(Definition(""" "delayBeforeMs": 300, """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        Stopwatch.GetElapsedTime(started, instants[0]).Should().BeGreaterThan(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Run_DelayBeforeMsWithRetry_PausesOnceBeforeTheFirstAttemptNotBeforeEachRetry()
    {
        // Given
        var (respond, instants) = Timestamping(DoneOnRead(3));
        using var harness       = new PipelineHarness(respond);

        // When
        var outcome = await harness.Run(Definition(""" "delayBeforeMs": 600, "retry": { "attempts": 3, "intervalMs": 0 }, """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        instants.Should().HaveCount(3);
        Stopwatch.GetElapsedTime(instants[0], instants[1]).Should().BeLessThan(TimeSpan.FromMilliseconds(400));
        Stopwatch.GetElapsedTime(instants[1], instants[2]).Should().BeLessThan(TimeSpan.FromMilliseconds(400));
    }

    [Fact]
    public async Task Run_DelayAfterMs_HoldsBackTheNextTestsRequest()
    {
        // Given
        var (respond, instants) = Timestamping(DoneOnRead(1));
        using var harness       = new PipelineHarness(respond);

        // When
        var first  = await harness.Run(Definition(""" "delayAfterMs": 300, """));
        var second = await harness.Run(Definition());

        // Then
        first.Passed.Should().BeTrue(first.Message);
        second.Passed.Should().BeTrue(second.Message);
        Stopwatch.GetElapsedTime(instants[0], instants[1]).Should().BeGreaterThan(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Run_DelayAfterMsOnAFailingTest_StillPauses()
    {
        // Given — the service answers 500 where 200 is expected
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.InternalServerError, "{}"));
        var started       = Stopwatch.GetTimestamp();

        // When
        var outcome = await harness.Run(Definition(""" "delayAfterMs": 300, """));

        // Then
        outcome.Passed.Should().BeFalse();
        Stopwatch.GetElapsedTime(started).Should().BeGreaterThan(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Run_DelayAfterMsOnATestWhoseSettingsAreRejected_DoesNotPause()
    {
        // Given
        using var harness = new PipelineHarness(DoneOnRead(1));
        var started       = Stopwatch.GetTimestamp();

        // When
        var outcome = await harness.Run(Definition(""" "delayAfterMs": 2000, "retry": { "attempts": 0 }, """));

        // Then
        outcome.Passed.Should().BeFalse();
        Stopwatch.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromMilliseconds(1500));
    }

    #endregion
}
