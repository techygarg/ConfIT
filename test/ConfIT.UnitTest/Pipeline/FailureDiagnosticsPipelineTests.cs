using ConfIT.Config;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     What a failing test prints about the request it sent, through the real <see cref="BaseTest" /> pipeline. The
///     harness collects the console lines in <see cref="PipelineHarness.Output" />, so nothing here touches the
///     process-wide console.
/// </summary>
public class FailureDiagnosticsPipelineTests
{
    private const string BlockHeading = "Request that failed:";

    private sealed class StaticToken(string header, string token) : IAuthTokenProvider
    {
        public string HeaderKey() => header;
        public string Token() => token;
    }

    private static string Definition(
        string requestExtras = "", string response = """ "statusCode": 200, "body": { "ok": true } """,
        string testExtras = "", string body = """{ "name": "x" }""") => $$"""
        { "Fails": { {{testExtras}} "api": {
            "request": { "method": "POST", "path": "/api/user", "body": {{body}} {{requestExtras}} },
            "response": { {{response}} } } } }
        """;

    private static PipelineHarness Answering(HttpStatusCode status, string body = """{ "error": "no" }""",
        IReadOnlyDictionary<string, string>? headers = null, IAuthTokenProvider? tokenProvider = null,
        Action<SuiteConfig>? configure = null) =>
        new(new StubResponse(status, body, Headers: headers), configure, tokenProvider: tokenProvider);

    #region Assertion failures

    [Fact]
    public async Task Run_BodyDoesNotMatch_PrintsTheRequestTheResponseTheElapsedTimeAndCurl()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest, headers: new Dictionary<string, string> { ["X-Reply"] = "r1" });

        // When
        var outcome = await harness.Run(Definition());

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        harness.Output.ToString().Should()
            .Contain(BlockHeading)
            .And.Contain("POST http://pipeline.test/api/user")
            .And.Contain("Content-Type: application/json")
            .And.Contain("\"name\": \"x\"")
            .And.Contain("400 Bad Request in ")
            .And.Contain("X-Reply: r1")
            .And.Contain(" ms")
            .And.Contain("curl -X 'POST' 'http://pipeline.test/api/user'");
    }

    [Fact]
    public async Task Run_RequestWithParams_PrintsTheEncodedQueryStringInTheUrlAndInCurl()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest);

        // When
        await harness.Run(Definition(requestExtras: """, "params": { "email": "a@b.c" }"""));

        // Then
        harness.Output.ToString().Should().Contain("POST http://pipeline.test/api/user?email=a%40b.c")
            .And.Contain("curl -X 'POST' 'http://pipeline.test/api/user?email=a%40b.c'");
    }

    [Fact]
    public async Task Run_RequestUsesAnInjectedVariable_PrintsTheResolvedValue()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest);
        const string definition = """
            Fails:
              vars:
                id: "{{$randomInt(7,7)}}"
              api:
                request:
                  method: GET
                  path: "/api/user/{{id}}"
                response:
                  statusCode: 200
            """;

        // When
        await harness.Run(definition);

        // Then
        harness.Output.ToString().Should().Contain("GET http://pipeline.test/api/user/7").And.NotContain("{{id}}");
    }

    [Fact]
    public async Task Run_BodyWithASingleQuote_KeepsCurlsBodyAsOneQuotedArgument()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest);

        // When
        await harness.Run(Definition(body: """{ "name": "O'Brien" }"""));

        // Then
        harness.Output.ToString().Should().Contain("O'\\''Brien");
    }

    [Fact]
    public async Task Run_EmptyPathAgainstTheBaseUrl_PrintsTheBaseUrlAsTheRequestUrl()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest);
        const string definition = """
            Fails:
              api:
                request:
                  method: GET
                  path: ""
                response:
                  statusCode: 200
            """;

        // When
        await harness.Run(definition);

        // Then
        harness.Output.ToString().Should().Contain("GET http://pipeline.test/");
    }

    #endregion

    #region Transport and other failures

    [Fact]
    public async Task Run_ConnectionRefused_PrintsTheRequestWithoutAResponseAndKeepsTheExceptionType()
    {
        // Given
        using var harness = new PipelineHarness(_ => throw new HttpRequestException("connection refused"));

        // When
        var outcome = await harness.Run(Definition());

        // Then
        outcome.Exception.Should().BeOfType<HttpRequestException>();
        harness.Output.ToString().Should()
            .Contain(BlockHeading).And.Contain("POST http://pipeline.test/api/user")
            .And.Contain("none — the request failed after ").And.Contain("curl -X 'POST'")
            .And.NotContain("400 Bad Request").And.NotContain("200 OK");
    }

    [Fact]
    public async Task Run_RequestTimesOut_PrintsTheSameBlockAndKeepsTheTimeoutExceptionType()
    {
        // Given
        using var harness = new PipelineHarness(_ => throw new TaskCanceledException("timed out"));

        // When
        var outcome = await harness.Run(Definition());

        // Then
        outcome.Exception.Should().BeOfType<TaskCanceledException>();
        harness.Output.ToString().Should().Contain(BlockHeading).And.Contain("none — the request failed after ");
    }

    [Fact]
    public async Task Run_FailureAfterAnAcceptableResponse_PrintsTheBlockAndKeepsTheExceptionType()
    {
        // Given — status and body match, so verification passes; extract fails afterwards
        using var harness = Answering(HttpStatusCode.OK, """{ "ok": true }""");
        var definition = Definition(response: """ "statusCode": 200, "body": { "ok": true }, "extract": { "gone": "$.body.nothing" } """);

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Exception.Should().NotBeOfType<ConfITAssertionException>();
        harness.Output.ToString().Should().Contain(BlockHeading).And.Contain("200 OK in ");
    }

    [Fact]
    public async Task Run_FailureBeforeAnyRequest_PrintsNoBlock()
    {
        // Given
        using var harness = Answering(HttpStatusCode.OK);
        var definition = Definition(requestExtras: """, "headers": { "X-Who": "{{undefined_variable_for_diagnostics}}" }""");

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Exception.Should().BeOfType<UndefinedVariableException>();
        harness.CallCount.Should().Be(0);
        harness.Output.ToString().Should().NotContain(BlockHeading).And.NotContain("curl");
    }

    #endregion

    #region Secrets

    [Fact]
    public async Task Run_BearerTokenAndAFailingTest_MasksTheTokenInEveryPlace()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest, tokenProvider: new StaticToken("Authorization", "Bearer t0ps3cret"));

        // When
        await harness.Run(Definition());

        // Then
        var output = harness.Output.ToString();
        output.Should().NotContain("t0ps3cret");
        output.Should().Contain("Authorization: ***").And.Contain("-H 'Authorization: ***'");
        harness.Requests.Single().Headers["Authorization"].Should().Be("Bearer t0ps3cret");
    }

    [Fact]
    public async Task Run_ApiKeyProviderWithItsOwnHeader_MasksThatHeaderWithoutItBeingListed()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest, tokenProvider: new StaticToken("X-Api-Key", "k3y-value"));

        // When
        await harness.Run(Definition());

        // Then
        harness.Output.ToString().Should().NotContain("k3y-value").And.Contain("X-Api-Key: ***");
    }

    [Fact]
    public async Task Run_ProxyAuthorizationCookieAndSetCookie_AreAllMasked()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest,
            headers: new Dictionary<string, string> { ["Set-Cookie"] = "session=s3ssion" });

        // When
        await harness.Run(Definition(requestExtras:
            """, "headers": { "Proxy-Authorization": "Basic p4ssword", "Cookie": "c=c00kie" }"""));

        // Then
        var output = harness.Output.ToString();
        output.Should().NotContain("p4ssword").And.NotContain("c00kie").And.NotContain("s3ssion");
        output.Should().Contain("Proxy-Authorization: ***").And.Contain("Cookie: ***").And.Contain("Set-Cookie: ***");
    }

    [Theory]
    [InlineData("$.headers")]
    [InlineData("$")]
    public async Task Run_AssertionOnWhatHoldsASecretResponseHeaderFails_NeitherMessageNorOutputShowsIt(string path)
    {
        // Given — the service answers with a header the suite's redactHeaders names
        using var harness = Answering(HttpStatusCode.OK, """{ "ok": true }""",
            headers: new Dictionary<string, string> { ["X-Internal-Secret"] = "s3cr3t-value" },
            configure: config => config.RedactHeaders.Add("X-Internal-Secret"));

        // When
        var outcome = await harness.Run(Definition(response: $$""" "statusCode": 200, "body": { "ok": true }, "matcher": { "assert": [ { "path": "{{path}}", "eq": {} } ] } """));

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().NotContain("s3cr3t-value").And.Contain("x-internal-secret");
        harness.Output.ToString().Should().NotContain("s3cr3t-value");
    }

    [Fact]
    public async Task Run_TestSetsTheAuthHeaderItself_ItsValueIsSentAloneInsteadOfTheSuites()
    {
        // Given — a suite token, and a test that sends a bad one to see the 401
        using var harness = Answering(HttpStatusCode.Unauthorized, tokenProvider: new StaticToken("Authorization", "Bearer suite-token"));

        // When
        await harness.Run(Definition(requestExtras: """, "headers": { "authorization": "Bearer bad-token" }""",
            response: """ "statusCode": 401, "body": { "error": "no" } """));

        // Then
        harness.Requests.Single().Headers["Authorization"].Should().Be("Bearer bad-token");
    }

    [Fact]
    public async Task Run_TestLeavesTheAuthHeaderEmpty_TheSuiteTokenIsStillSent()
    {
        // Given — `Authorization:` with no value, as a {{variable}} that resolved to nothing would leave it
        using var harness = Answering(HttpStatusCode.OK, """{ "ok": true }""", tokenProvider: new StaticToken("Authorization", "Bearer suite-token"));

        // When
        await harness.Run(Definition(requestExtras: """, "headers": { "Authorization": "" }""",
            response: """ "statusCode": 200, "body": { "ok": true } """));

        // Then
        harness.Requests.Single().Headers["Authorization"].Should().Be("Bearer suite-token");
    }

    [Fact]
    public async Task Run_HeaderNamedInRedactHeaders_IsMaskedInTheBlockAndInCurl()
    {
        // Given
        using var harness = Answering(HttpStatusCode.BadRequest, configure: config => config.RedactHeaders.Add("X-Internal-Secret"));

        // When
        await harness.Run(Definition(requestExtras: """, "headers": { "x-internal-secret": "s3cr3t-value" }"""));

        // Then
        var output = harness.Output.ToString();
        output.Should().NotContain("s3cr3t-value");
        output.Should().Contain("x-internal-secret: ***").And.Contain("-H 'x-internal-secret: ***'");
    }

    [Fact]
    public async Task Run_TransportFailureOnARequestWithAnAuthorizationHeader_NeverPrintsTheToken()
    {
        // Given
        using var harness = new PipelineHarness(_ => throw new HttpRequestException("refused"),
            tokenProvider: new StaticToken("Authorization", "Bearer t0ps3cret"));

        // When
        await harness.Run(Definition());

        // Then
        harness.Output.ToString().Should().NotContain("t0ps3cret").And.Contain("Authorization: ***");
    }

    [Fact]
    public async Task Run_ExpectedSecretHeaderDiffers_NeitherTheMessageNorTheOutputShowsEitherValue()
    {
        // Given
        using var harness = Answering(HttpStatusCode.OK, """{ "ok": true }""",
            headers: new Dictionary<string, string> { ["Set-Cookie"] = "session=r3al-s3cret" });

        // When
        var outcome = await harness.Run(Definition(
            response: """ "statusCode": 200, "headers": { "Set-Cookie": "session=0ther-expected" }, "body": { "ok": true } """));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("Set-Cookie");
        foreach (var text in new[] { outcome.Message, harness.Output.ToString() })
            text.Should().NotContain("r3al-s3cret").And.NotContain("0ther-expected");
    }

    [Fact]
    public async Task Run_HeaderNamedInRedactHeadersFailsItsPattern_NeitherTheMessageNorTheOutputShowsTheValue()
    {
        // Given
        using var harness = Answering(HttpStatusCode.OK, """{ "ok": true }""",
            headers: new Dictionary<string, string> { ["X-Internal-Secret"] = "abc-s3cret" },
            configure: config => config.RedactHeaders.Add("X-Internal-Secret"));

        // When
        var outcome = await harness.Run(Definition(response: """
            "statusCode": 200, "body": { "ok": true },
            "matcher": { "headers": { "pattern": { "X-Internal-Secret": "^\\d+$" } } }
            """));

        // Then
        outcome.Message.Should().Contain("X-Internal-Secret");
        foreach (var text in new[] { outcome.Message, harness.Output.ToString() })
            text.Should().NotContain("abc-s3cret");
    }

    [Fact]
    public async Task Run_AssertionOnASecretHeaderFails_NeitherTheMessageNorTheOutputShowsTheValue()
    {
        // Given
        using var harness = Answering(HttpStatusCode.OK, """{ "ok": true }""",
            headers: new Dictionary<string, string> { ["Set-Cookie"] = "session=r3al-s3cret" });

        // When
        var outcome = await harness.Run(Definition(response: """
            "statusCode": 200, "body": { "ok": true },
            "matcher": { "assert": [ { "path": "$.headers['set-cookie']", "startsWith": "other=" } ] }
            """));

        // Then
        outcome.Message.Should().Contain("startsWith");
        foreach (var text in new[] { outcome.Message, harness.Output.ToString() })
            text.Should().NotContain("r3al-s3cret").And.NotContain("other=");
    }

    #endregion

    #region Quiet when nothing failed

    [Fact]
    public async Task Run_PassingTest_PrintsNoRequestBlockAndNoCurl()
    {
        // Given
        using var harness = Answering(HttpStatusCode.OK, """{ "ok": true }""", tokenProvider: new StaticToken("Authorization", "Bearer t0ps3cret"));

        // When
        var outcome = await harness.Run(Definition());

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.Output.ToString().Should().Contain("Actual:").And.NotContain(BlockHeading).And.NotContain("curl");
    }

    [Fact]
    public async Task Run_TestSkippedByTheFilter_PrintsNoBlock()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.BadRequest), filter: TestFilter.CreateForTests("SomeOtherTest"));

        // When
        await harness.Run(Definition());

        // Then
        harness.CallCount.Should().Be(0);
        harness.Output.ToString().Should().NotContain(BlockHeading);
    }

    #endregion
}
