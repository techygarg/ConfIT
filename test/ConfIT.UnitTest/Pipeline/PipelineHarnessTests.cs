namespace ConfIT.UnitTest.Pipeline;

public class PipelineHarnessTests
{
    private const string GetUserYaml = """
        GetUser:
          api:
            request:
              method: GET
              path: /api/user/7
            response:
              statusCode: 200
              body:
                id: 7
        """;

    private const string GetUserJson = """
        { "GetUser": { "api": {
            "request":  { "method": "GET", "path": "/api/user/7" },
            "response": { "statusCode": 200, "body": { "id": 7 } } } } }
        """;

    private static readonly StubResponse UserResponse = new(Body: """{"id":7}""");

    [Fact]
    public async Task Run_SameDefinitionTwice_UsesDistinctTestNames()
    {
        // Given
        using var harness = new PipelineHarness(UserResponse);

        // When
        var first  = await harness.Run(GetUserYaml);
        var second = await harness.Run(GetUserYaml);

        // Then
        first.TestName.Should().StartWith("GetUser_").And.NotBe(second.TestName);
        first.Exception.Should().BeNull();
        second.Exception.Should().BeNull();
    }

    [Theory]
    [InlineData(GetUserYaml)]
    [InlineData(GetUserJson)]
    public async Task Run_YamlOrJsonDefinition_ExecutesIt(string definition)
    {
        // Given
        using var harness = new PipelineHarness(UserResponse);

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Exception.Should().BeNull();
        harness.CallCount.Should().Be(1);
    }

    [Fact]
    public async Task Run_Definition_CapturesTheRequestSent()
    {
        // Given
        using var harness = new PipelineHarness(UserResponse);

        // When
        await harness.Run(GetUserYaml);

        // Then
        var request = harness.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Get);
        request.Uri.PathAndQuery.Should().Be("/api/user/7");
    }

    [Fact]
    public async Task Run_ResponderChoosingPerCall_ServesEachCallItsOwnResponse()
    {
        // Given — the first call is answered with a server error, the second with the user
        var calls = 0;
        using var harness = new PipelineHarness(_ =>
            Task.FromResult(++calls == 1 ? new StubResponse(HttpStatusCode.ServiceUnavailable) : UserResponse));

        // When
        var first  = await harness.Run(GetUserYaml);
        var second = await harness.Run(GetUserYaml);

        // Then
        first.Passed.Should().BeFalse();
        second.Exception.Should().BeNull();
        harness.CallCount.Should().Be(2);
    }

    [Fact]
    public async Task Run_ResponderThatThrows_ReportsTheTransportFaultAndStillCountsTheCall()
    {
        // Given
        using var harness = new PipelineHarness(_ => throw new HttpRequestException("connection refused"));

        // When
        var outcome = await harness.Run(GetUserYaml);

        // Then
        outcome.Exception.Should().BeOfType<HttpRequestException>().Which.Message.Should().Be("connection refused");
        harness.CallCount.Should().Be(1);
    }

    [Fact]
    public async Task Run_DefinitionWithTwoTests_Throws()
    {
        // Given
        using var harness = new PipelineHarness(UserResponse);
        const string TwoTests = GetUserYaml + "\nGetAgain:\n  api: {}\n";

        // When
        var act = () => harness.Run(TwoTests);

        // Then
        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*exactly one test*");
    }

    [Theory]
    [InlineData("Empty:", "needs an 'api' block")]
    [InlineData("Tagged:\n  tags: [smoke]", "needs an 'api' block")]
    [InlineData("NoResponse:\n  api:\n    request: { method: GET, path: /a }", "api.response")]
    [InlineData("NoRequest:\n  api:\n    response: { statusCode: 200 }", "api.request")]
    public async Task Run_TestWithNoApiBlock_FailsNamingTheTestInsteadOfANullReference(string definition, string named)
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse());

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>()
            .Which.Message.Should().Contain(named);
    }

    [Theory]
    [InlineData("extract: { id: \"$.body.items[\" }", "extract 'id'")]
    [InlineData("matcher: { semantic: { items__*__id: isUuid } }", "items__*__id")]
    [InlineData("matcher: { semantic: { id: \"hasLength(abc)\" } }", "hasLength")]
    [InlineData("matcher: { semantic: { id: \"greaterThan(x)\" } }", "greaterThan")]
    [InlineData("matcher: { semantic: { id: isUUID } }", "isUuid")]
    public async Task Run_DefinitionMistakeInTheExpectedResponse_FailsBeforeTheRequestNamingIt(string responseExtra, string named)
    {
        // Given
        var requests = 0;
        using var harness = new PipelineHarness(_ =>
        {
            requests++;
            return Task.FromResult(new StubResponse(HttpStatusCode.OK, "{}"));
        });

        // When
        var outcome = await harness.Run($$"""
            Check:
              api:
                request: { method: GET, path: /a }
                response:
                  statusCode: 200
                  body: {}
                  {{responseExtra}}
            """);

        // Then
        outcome.Exception.Should().NotBeNull();
        outcome.Exception!.Message.Should().Contain(named);
        requests.Should().Be(0);
    }

    [Fact]
    public async Task Run_ValueOfTheWrongTypeInTheTest_NamesTheTestAndTheKey()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse());

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                retry: { attempts: three }
                request: { method: GET, path: /a }
                response: { statusCode: 200, body: {} }
            """);

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>()
            .Which.Message.Should().Contain("Check").And.Contain("api.retry.attempts").And.Contain("three");
    }

    [Fact]
    public async Task Run_MockStubWithNoMethod_FailsNamingTheInteraction()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(), config => config.MockServerUrl = $"http://localhost:{ConfIT.UnitTest.Server.Http.TestPort.GetFree()}");

        // When
        var outcome = await harness.Run("""
            Check:
              mock:
                interactions:
                  - request: { path: /api/demo }
                    response: { statusCode: 200 }
              api:
                request: { method: GET, path: /api/thing }
                response: { statusCode: 200, body: {} }
            """);

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>()
            .Which.Message.Should().Contain("mock.interactions[0]").And.Contain("request.method is missing");
    }
}
