using System.IO;
using ConfIT.Config;
using ConfIT.UnitTest.Server.Http;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     <c>mock.strict</c>, <c>verify</c> and <c>responses</c> through the real pipeline. The stubbed service calls the
///     mock server over HTTP, as a real service would, then answers the test.
/// </summary>
public class MockVerificationPipelineTests : IDisposable
{
    private readonly string     _mockUrl = $"http://localhost:{TestPort.GetFree()}";
    private readonly HttpClient _service = new();

    public void Dispose() => _service.Dispose();

    private PipelineHarness Harness(Func<HttpClient, string, Task<StubResponse>> serviceBehaviour, Action<SuiteConfig>? configure = null) =>
        new(_ => serviceBehaviour(_service, _mockUrl), config =>
        {
            config.MockServerUrl = _mockUrl;
            configure?.Invoke(config);
        });

    private static string Definition(string mock, string apiExtras = "", int status = 200, string body = "{}") => $$"""
        { "Call": { {{mock}}
            "api": { {{apiExtras}}
                "request": { "method": "GET", "path": "/api/thing" },
                "response": { "statusCode": {{status}}, "body": {{body}} } } } }
        """;

    private const string DemoStub = """{ "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200, "body": {} } }""";

    private static Func<HttpClient, string, Task<StubResponse>> CallsDemoTimes(int times) => async (client, url) =>
    {
        for (var call = 0; call < times; call++) await client.GetAsync($"{url}/api/demo");
        return new StubResponse(HttpStatusCode.OK, "{}");
    };

    #region Without a mock server

    // A suite without a mock server ignores a test's stubs, as it always has, so one file can serve a component and an
    // integration suite. A call check is different: nothing could count the calls, so the test would pass unchecked.

    private static (PipelineHarness Harness, Func<int> Requests) WithoutAMockServer()
    {
        var requests = 0;
        var harness  = new PipelineHarness(_ =>
        {
            requests++;
            return Task.FromResult(new StubResponse(HttpStatusCode.OK, "{}"));
        });
        return (harness, () => requests);
    }

    [Fact]
    public async Task Run_VerifyWithoutAMockServer_FailsBeforeTheRequestNamingTheMissingServer()
    {
        // Given
        var (harness, requests) = WithoutAMockServer();
        using var _ = harness;

        // When
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "count": 2 } } ] },"""));

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>()
            .Which.Message.Should().Contain("verify").And.Contain("no mock server");
        requests().Should().Be(0);
    }

    [Fact]
    public async Task Run_StrictWithoutAMockServer_FailsBeforeTheRequestNamingTheMissingServer()
    {
        // Given
        var (harness, requests) = WithoutAMockServer();
        using var _ = harness;

        // When
        var outcome = await harness.Run(Definition($$""" "mock": { "strict": true, "interactions": [ {{DemoStub}} ] },"""));

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>()
            .Which.Message.Should().Contain("mock.strict").And.Contain("no mock server");
        requests().Should().Be(0);
    }

    [Fact]
    public async Task Run_StubsOnlyWithoutAMockServer_AreIgnoredAsBefore()
    {
        // Given
        var (harness, requests) = WithoutAMockServer();
        using var _ = harness;

        // When
        var outcome = await harness.Run(Definition($$""" "mock": { "interactions": [ {{DemoStub}} ] },"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        requests().Should().Be(1);
    }

    #endregion

    #region One verdict

    [Fact]
    public async Task Run_CountMismatchAndStatusMismatch_ReportsBothInOneFailure()
    {
        // Given — the stub is called once where two are expected, and the service answers 500 where 200 is expected
        using var harness = Harness(async (client, url) =>
        {
            await client.GetAsync($"{url}/api/demo");
            return new StubResponse(HttpStatusCode.InternalServerError, "{}");
        });

        // When
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "count": 2 } } ] },"""));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        var failures = ((ConfITAssertionException)outcome.Exception!).Failures;
        failures.Should().HaveCount(2);
        failures[0].Should().Contain("Status code");
        failures[1].Should().Be("Mock call count for GET /api/demo: expected 2 calls, got 1");
    }

    [Fact]
    public async Task Run_OnlyTheCountIsWrong_FailsWithTheMockFailureAlone()
    {
        // Given
        using var harness = Harness(CallsDemoTimes(1));

        // When
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "count": 3 } } ] },"""));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>()
            .Which.Message.Should().Be("Mock call count for GET /api/demo: expected 3 calls, got 1");
    }

    [Fact]
    public async Task Run_CountsHold_Passes()
    {
        using var harness = Harness(CallsDemoTimes(2));
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "min": 1, "max": 3 } } ] },"""));
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_TransportErrorAndAWrongCount_KeepsTheTransportExceptionUnchanged()
    {
        // Given
        using var harness = Harness((_, _) => throw new HttpRequestException("connection refused"));

        // When
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "count": 1 } } ] },"""));

        // Then
        outcome.Exception.Should().BeOfType<HttpRequestException>();
    }

    #endregion

    #region After the last attempt

    [Fact]
    public async Task Run_RetriedThreeTimesAndTheStubIsCalledOncePerAttempt_CountsEveryAttemptAndPasses()
    {
        // Given — pending twice, then done; each attempt makes one outbound call
        var reads = 0;
        using var harness = Harness(async (client, url) =>
        {
            await client.GetAsync($"{url}/api/demo");
            var done = Interlocked.Increment(ref reads) >= 3;
            return new StubResponse(HttpStatusCode.OK, $$"""{ "status": "{{(done ? "done" : "pending")}}" }""");
        });

        // When
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "count": 3 } } ] },""",
            apiExtras: """ "retry": { "attempts": 5, "intervalMs": 0 }, """,
            body: """{ "status": "done" }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.CallCount.Should().Be(3);
    }

    [Fact]
    public async Task Run_ResponseAlreadyPassesButTheCountIsWrong_IsNotRetriedIntoSatisfyingTheCount()
    {
        // Given — the response is right on the first attempt; `verify` wants 2 calls and each attempt makes one
        using var harness = Harness(CallsDemoTimes(1));

        // When
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "count": 2 } } ] },""",
            apiExtras: """ "retry": { "attempts": 3, "intervalMs": 0 }, """));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>().Which.Message.Should().Contain("expected 2 calls, got 1");
        harness.CallCount.Should().Be(1);
    }

    [Fact]
    public async Task Run_RetriesExhaustedAndTheCountIsWrong_KeepsTheAttemptCountAndListsBothProblems()
    {
        // Given — the response never settles
        using var harness = Harness(async (client, url) =>
        {
            await client.GetAsync($"{url}/api/demo");
            return new StubResponse(HttpStatusCode.OK, """{ "status": "pending" }""");
        });

        // When
        var outcome = await harness.Run(Definition(
            $$""" "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" }, "response": { "statusCode": 200 }, "verify": { "count": 9 } } ] },""",
            apiExtras: """ "retry": { "attempts": 2, "intervalMs": 0 }, """,
            body: """{ "status": "done" }"""));

        // Then
        outcome.Message.Should().StartWith("Failed after 2 attempts").And.Contain("expected 9 calls, got 2");
    }

    #endregion

    #region Strict mode

    [Fact]
    public async Task Run_StrictAndTheServiceCallsAnUndeclaredPath_FailsNamingTheRequestAndTheClosestStub()
    {
        // Given
        using var harness = Harness(async (client, url) =>
        {
            await client.GetAsync($"{url}/api/other?x=1");
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run(Definition($$""" "mock": { "strict": true, "interactions": [ {{DemoStub}} ] },"""));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>()
            .Which.Message.Should().Contain("Unmatched outbound request: GET /api/other?x=1").And.Contain("closest stub: GET /api/demo");
    }

    [Fact]
    public async Task Run_StrictAndAnUnmatchedCallAndAWrongStatus_OneFailureListsBoth()
    {
        // Given
        using var harness = Harness(async (client, url) =>
        {
            await client.GetAsync($"{url}/api/other");
            return new StubResponse(HttpStatusCode.NotFound, "{}");
        });

        // When
        var outcome = await harness.Run(Definition($$""" "mock": { "strict": true, "interactions": [ {{DemoStub}} ] },"""));

        // Then
        outcome.Message.Should().StartWith("2 verification failures:").And.Contain("Status code").And.Contain("Unmatched outbound request");
    }

    [Fact]
    public async Task Run_StrictAndEveryCallMatches_Passes()
    {
        using var harness = Harness(CallsDemoTimes(1));
        var outcome = await harness.Run(Definition($$""" "mock": { "strict": true, "interactions": [ {{DemoStub}} ] },"""));
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_NoMockBlockAndTheServiceMakesAnUnmatchedCall_StillPassesAsBefore()
    {
        // Given — "discover what a service calls": no mock block, the call is a silent 404
        using var harness = Harness(async (client, url) =>
        {
            var status = (await client.GetAsync($"{url}/api/anything")).StatusCode;
            status.Should().Be(HttpStatusCode.NotFound);
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run(Definition(mock: string.Empty));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_StrictFlagFromAnEarlierTest_DoesNotLeakIntoTheNextTestWithoutAMockBlock()
    {
        // Given
        using var harness = Harness(async (client, url) =>
        {
            await client.GetAsync($"{url}/api/other");
            return new StubResponse(HttpStatusCode.OK, "{}");
        });
        var strict = await harness.Run(Definition($$""" "mock": { "strict": true, "interactions": [ {{DemoStub}} ] },"""));

        // When
        var plain = await harness.Run(Definition(mock: string.Empty));

        // Then
        strict.Passed.Should().BeFalse();
        plain.Passed.Should().BeTrue(plain.Message);
    }

    #endregion

    #region Sequenced responses and injection

    [Fact]
    public async Task Run_ResponsesOf500Then200_TheServiceSeesBothInOrder()
    {
        // Given — the service retries once on a 5xx, like the example provider
        var seen = new List<HttpStatusCode>();
        using var harness = Harness(async (client, url) =>
        {
            var first = await client.GetAsync($"{url}/api/demo");
            seen.Add(first.StatusCode);
            if ((int)first.StatusCode >= 500) seen.Add((await client.GetAsync($"{url}/api/demo")).StatusCode);
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run(Definition("""
            "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" },
                "responses": [ { "statusCode": 500 }, { "statusCode": 200, "body": {} } ],
                "verify": { "count": 2 } } ] },
            """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        seen.Should().Equal(HttpStatusCode.InternalServerError, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Run_InteractionWithBothResponseAndResponses_FailsBeforeAnyRequest()
    {
        // Given
        using var harness = Harness(CallsDemoTimes(1));

        // When
        var outcome = await harness.Run(Definition("""
            "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" },
                "response": { "statusCode": 200 }, "responses": [ { "statusCode": 200 } ] } ] },
            """));

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>().Which.Message.Should().Contain("mock.interactions[0] (GET /api/demo): has both");
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_VariablesInResponsesEntriesAndInVerifyBody_AreInjectedLikeInResponse()
    {
        // Given — the service posts the generated email, and echoes what the mock answers
        string? echoed = null;
        using var harness = Harness(async (client, url) =>
        {
            echoed = await (await client.GetAsync($"{url}/api/demo")).Content.ReadAsStringAsync();
            var email = JObject.Parse(echoed)["email"]!.Value<string>();
            using var content = new StringContent($$"""{ "email": "{{email}}" }""", System.Text.Encoding.UTF8, "application/json");
            await client.PostAsync($"{url}/api/check", content);
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run("""
            { "Call": { "vars": { "email": "{{$randomEmail}}" },
                "mock": { "interactions": [
                    { "request": { "method": "GET", "path": "/api/demo" },
                      "responses": [ { "statusCode": 200, "body": { "email": "{{email}}" } } ] },
                    { "request": { "method": "POST", "path": "/api/check" }, "response": { "statusCode": 200 },
                      "verify": { "count": 1, "body": { "email": "{{email}}" } } } ] },
                "api": { "request": { "method": "GET", "path": "/api/thing" },
                         "response": { "statusCode": 200, "body": {} } } } }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        echoed.Should().Contain("@example.com");
    }

    [Fact]
    public async Task Run_BodyFromFileInAResponsesEntry_IsLoadedAndOverridden()
    {
        // Given
        using var folder = new TempDirectory();
        File.WriteAllText(Path.Combine(folder.FullPath, "valid.json"), """{ "isValid": false, "who": "file" }""");
        string? seen = null;
        using var harness = Harness(async (client, url) =>
        {
            seen = await (await client.GetAsync($"{url}/api/demo")).Content.ReadAsStringAsync();
            return new StubResponse(HttpStatusCode.OK, "{}");
        }, config => config.ResponseBodyFolder = folder.FullPath);

        // When
        var outcome = await harness.Run(Definition("""
            "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" },
                "responses": [ { "statusCode": 200, "bodyFromFile": "valid.json", "override": { "isValid": true } } ] } ] },
            """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        JObject.Parse(seen!).Should().BeEquivalentTo(JObject.Parse("""{ "isValid": true, "who": "file" }"""));
    }

    #endregion
}
