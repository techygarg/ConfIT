using ConfIT.Config;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>Mock-only fields and text stubs through the real pipeline; the stubbed service calls the mock over HTTP.</summary>
public class MockFieldsPipelineTests : IDisposable
{
    private readonly string     _mockUrl = $"http://localhost:{TestPort.GetFree()}";
    private readonly HttpClient _service = new();

    public void Dispose() => _service.Dispose();

    private PipelineHarness Harness(Func<HttpClient, string, Task<StubResponse>> behaviour) =>
        new(_ => behaviour(_service, _mockUrl), config => config.MockServerUrl = _mockUrl);

    [Theory]
    [InlineData(""" "delayMs": 100 """, "delayMs")]
    [InlineData(""" "fault": "emptyResponse" """, "fault")]
    [InlineData(""" "contentType": "text/plain" """, "contentType")]
    public async Task Run_MockOnlyFieldOnApiResponse_FailsNamingTheTestAndTheFieldBeforeAnyRequest(string field, string name)
    {
        // Given
        using var harness = Harness((_, _) => Task.FromResult(new StubResponse(HttpStatusCode.OK, "{}")));

        // When
        var outcome = await harness.Run($$"""
            { "Check": { "api": {
                "request": { "method": "GET", "path": "/api/thing" },
                "response": { "statusCode": 200, "body": {}, {{field}} } } } }
            """);

        // Then
        outcome.Exception.Should().BeOfType<System.IO.InvalidDataException>()
            .Which.Message.Should().Contain(outcome.TestName).And.Contain($"api.response.{name} applies to mock responses only");
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_StubTextWithAVariable_TheServiceReceivesTheInjectedTextAndType()
    {
        // Given
        string? text = null, type = null;
        using var harness = Harness(async (client, url) =>
        {
            var response = await client.GetAsync($"{url}/api/demo");
            text = await response.Content.ReadAsStringAsync();
            type = response.Content.Headers.ContentType?.MediaType;
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run("""
            { "Call": { "vars": { "who": "alice" },
                "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" },
                    "response": { "statusCode": 200, "bodyText": "hello {{who}}", "contentType": "text/plain" } } ] },
                "api": { "request": { "method": "GET", "path": "/api/thing" },
                         "response": { "statusCode": 200, "body": {} } } } }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        text.Should().Be("hello alice");
        type.Should().Be("text/plain");
    }

    [Fact]
    public async Task Run_StubFaultInAnInteraction_TheServiceSeesAFailedCallAndVerifyCountsIt()
    {
        // Given
        var failures = 0;
        using var harness = Harness(async (client, url) =>
        {
            try { await client.GetAsync($"{url}/api/demo"); }
            catch (HttpRequestException) { failures++; }
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run("""
            { "Call": { "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" },
                    "response": { "fault": "emptyResponse" }, "verify": { "count": 1 } } ] },
                "api": { "request": { "method": "GET", "path": "/api/thing" },
                         "response": { "statusCode": 200, "body": {} } } } }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        failures.Should().Be(1);
    }

    [Fact]
    public async Task Run_StubWithBothBodyAndBodyText_FailsNamingBothFieldsBeforeAnyRequest()
    {
        // Given
        using var harness = Harness((_, _) => Task.FromResult(new StubResponse(HttpStatusCode.OK, "{}")));

        // When
        var outcome = await harness.Run("""
            { "Call": { "mock": { "interactions": [ { "request": { "method": "GET", "path": "/api/demo" },
                    "response": { "statusCode": 200, "body": { "a": 1 }, "bodyText": "text" } } ] },
                "api": { "request": { "method": "GET", "path": "/api/thing" },
                         "response": { "statusCode": 200, "body": {} } } } }
            """);

        // Then
        outcome.Exception.Should().BeOfType<System.IO.InvalidDataException>().Which.Message.Should().Contain("has both 'body' and 'bodyText'");
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_WrongTypedDelayMsOnApiResponse_FailsNamingTheFieldBeforeAnyRequest()
    {
        // Given
        using var harness = Harness((_, _) => Task.FromResult(new StubResponse(HttpStatusCode.OK, "{}")));

        // When
        var outcome = await harness.Run("""
            { "Check": { "api": {
                "request": { "method": "GET", "path": "/api/thing" },
                "response": { "statusCode": 200, "body": {}, "delayMs": "slow" } } } }
            """);

        // Then
        outcome.Exception.Should().BeOfType<System.IO.InvalidDataException>()
            .Which.Message.Should().Contain("api.response.delayMs has the wrong type").And.Contain("slow");
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_VerifyBodyThatIsOnlyPartOfTheSentText_CountsNoCall()
    {
        // Given — the service sends "concatenate"; the verify body says "cat", which is a different value
        using var harness = Harness(async (client, url) =>
        {
            await client.PostAsync($"{url}/api/demo",
                new StringContent("""{ "name": "concatenate" }""", System.Text.Encoding.UTF8, "application/json"));
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run("""
            { "Call": { "mock": { "interactions": [ { "request": { "method": "POST", "path": "/api/demo" },
                    "response": { "statusCode": 200, "body": {} },
                    "verify": { "count": 1, "body": { "name": "cat" } } } ] },
                "api": { "request": { "method": "GET", "path": "/api/thing" },
                         "response": { "statusCode": 200, "body": {} } } } }
            """);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("expected 1 call").And.Contain("got 0");
    }

    [Fact]
    public async Task Run_VerifyBodyEqualToTheSentText_CountsTheCall()
    {
        // Given
        using var harness = Harness(async (client, url) =>
        {
            await client.PostAsync($"{url}/api/demo",
                new StringContent("""{ "price": "$5.00", "email": "a+b@x.com" }""", System.Text.Encoding.UTF8, "application/json"));
            return new StubResponse(HttpStatusCode.OK, "{}");
        });

        // When
        var outcome = await harness.Run("""
            { "Call": { "mock": { "interactions": [ { "request": { "method": "POST", "path": "/api/demo" },
                    "response": { "statusCode": 200, "body": {} },
                    "verify": { "count": 1, "body": { "price": "$5.00", "email": "a+b@x.com" } } } ] },
                "api": { "request": { "method": "GET", "path": "/api/thing" },
                         "response": { "statusCode": 200, "body": {} } } } }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }
}
