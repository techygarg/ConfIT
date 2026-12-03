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
}
