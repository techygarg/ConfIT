namespace ConfIT.UnitTest.Pipeline;

public class EmptyBodyPipelineTests
{
    private const string DeleteWithoutBody = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 204
        """;

    private const string DeleteWithNullBody = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 204
              body: ~
        """;

    private const string DeleteWithEmptyObjectBody = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 204
              body: {}
        """;

    private const string DeleteExpectingOkAndBody = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 200
              body:
                deleted: true
        """;

    private const string GetWithoutBody = """
        GetUser:
          api:
            request:
              method: GET
              path: /api/user/7
            response:
              statusCode: 200
        """;

    private const string GetWithBody = """
        GetUser:
          api:
            request:
              method: GET
              path: /api/user/7
            response:
              statusCode: 200
              body:
                id: 7
                name: alice
        """;

    private const string GetWithJsonStringBody = """
        GetHealth:
          api:
            request:
              method: GET
              path: /health
            response:
              statusCode: 200
              body: OK
        """;

    private const string CreateWithoutBody = """
        CreateUser:
          api:
            request:
              method: POST
              path: /api/user
              body:
                name: alice
            response:
              statusCode: 201
        """;

    private const string DeleteWithSemanticMatcher = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 204
              matcher:
                semantic:
                  id: isUuid
        """;

    private const string DeleteExtractingStatusCode = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 204
              extract:
                deletedStatus: $.statusCode
        """;

    private const string DeleteExtractingHeader = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 204
              extract:
                deletedRequestId: "$.headers['x-request-id']"
        """;

    private const string DeleteExtractingBodyField = """
        DeleteUser:
          api:
            request:
              method: DELETE
              path: /api/user/7
            response:
              statusCode: 204
              extract:
                deletedId: $.body.id
        """;

    private const string JsonUser       = """{"id":7,"name":"alice"}""";
    private const string HtmlGateway    = "<html><body>Bad Gateway</body></html>";
    private const string TextContent    = "text/plain; charset=utf-8";
    private const string HtmlContent    = "text/html; charset=utf-8";
    private const string UnknownCharset = "text/plain; charset=bogus-charset";

    #region Empty body expected

    [Fact]
    public async Task Execute_NoContentResponseAndOmittedBody_Passes()
    {
        // Given
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(DeleteWithoutBody);

        // Then
        outcome.Exception.Should().BeNull();
    }

    [Fact]
    public async Task Execute_NoContentResponseAndNullBody_Passes()
    {
        // Given
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(DeleteWithNullBody);

        // Then
        outcome.Exception.Should().BeNull();
    }

    [Fact]
    public async Task Execute_WhitespaceOnlyBodyAndOmittedBody_Passes()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, Body: " \r\n\t "));

        // When
        var outcome = await harness.Run(GetWithoutBody);

        // Then
        outcome.Exception.Should().BeNull();
    }

    [Fact]
    public async Task Execute_CreatedResponseWithOnlyLocationHeaderAndOmittedBody_Passes()
    {
        // Given
        var created = new StubResponse(HttpStatusCode.Created, ContentType: null,
            Headers: new Dictionary<string, string> { ["Location"] = "/api/user/7" });
        using var harness = new PipelineHarness(created);

        // When
        var outcome = await harness.Run(CreateWithoutBody);

        // Then
        outcome.Exception.Should().BeNull();
    }

    #endregion

    #region Body mismatch around an empty body

    [Fact]
    public async Task Execute_NoContentResponseAndEmptyObjectBody_FailsWithResponseBodyWasEmpty()
    {
        // Given
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(DeleteWithEmptyObjectBody);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("response body was empty");
    }

    [Fact]
    public async Task Execute_JsonResponseAndOmittedBody_FailsWithExpectedAnEmptyBodyAndShowsTheBody()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(Body: JsonUser));

        // When
        var outcome = await harness.Run(GetWithoutBody);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("expected an empty body").And.Contain(JsonUser);
    }

    [Fact]
    public async Task Execute_HtmlResponseAndOmittedBody_FailsWithExpectedAnEmptyBody()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(Body: HtmlGateway, ContentType: HtmlContent));

        // When
        var outcome = await harness.Run(GetWithoutBody);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("expected an empty body").And.Contain(HtmlGateway);
    }

    [Fact]
    public async Task Execute_NoContentResponseAndOmittedBodyWithSemanticMatcher_FailsNamingTheAbsentField()
    {
        // Given — an empty body does not short-circuit the matchers, so a semantic matcher on a field that is not there
        // cannot pass silently
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(DeleteWithSemanticMatcher);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("field 'id' was absent from the response");
    }

    #endregion

    #region Status is checked first

    [Fact]
    public async Task Execute_ServerErrorWithHtmlBody_ReportsStatusMismatch()
    {
        // Given
        using var harness = new PipelineHarness(
            new StubResponse(HttpStatusCode.InternalServerError, HtmlGateway, HtmlContent));

        // When
        var outcome = await harness.Run(GetWithBody);

        // Then
        outcome.Message.Should().Contain("InternalServerError");
        outcome.Exception.Should().NotBeAssignableTo<Newtonsoft.Json.JsonException>();
    }

    [Fact]
    public async Task Execute_NoContentResponseWhenOkAndBodyExpected_ReportsStatusMismatch()
    {
        // Given
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(DeleteExpectingOkAndBody);

        // Then
        outcome.Message.Should().Contain("NoContent");
        outcome.Exception.Should().NotBeAssignableTo<Newtonsoft.Json.JsonException>();
    }

    #endregion

    #region Unreadable charset

    [Fact]
    public async Task Execute_ServerErrorWithUnknownCharset_ReportsStatusMismatch()
    {
        // Given — .NET cannot decode a charset it does not know, which must not stop the status from being checked
        using var harness = new PipelineHarness(
            new StubResponse(HttpStatusCode.InternalServerError, "gateway failure", UnknownCharset));

        // When
        var outcome = await harness.Run(GetWithBody);

        // Then
        outcome.Message.Should().Contain("InternalServerError").And.NotContain("character set");
    }

    [Fact]
    public async Task Execute_NoContentResponseWithUnknownCharsetAndOmittedBody_Passes()
    {
        // Given
        using var harness = new PipelineHarness(
            new StubResponse(HttpStatusCode.NoContent, ContentType: UnknownCharset));

        // When
        var outcome = await harness.Run(DeleteWithoutBody);

        // Then
        outcome.Exception.Should().BeNull();
    }

    #endregion

    #region Non-JSON bodies

    [Fact]
    public async Task Execute_TextResponseAndJsonBodyExpected_FailsWithContentTypeAndExcerpt()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(Body: "service is up", ContentType: TextContent));

        // When
        var outcome = await harness.Run(GetWithBody);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("not JSON").And.Contain(TextContent).And.Contain("service is up");
    }

    [Fact]
    public async Task Execute_TextResponseAndJsonStringExpected_Passes()
    {
        // Given — ASSERT-009: a text body is a string at $.body, so `body: OK` is the text OK. FIX-002 failed this
        // case while any non-JSON body was an error; the text kind makes it assertable.
        using var harness = new PipelineHarness(new StubResponse(Body: "OK", ContentType: TextContent));

        // When
        var outcome = await harness.Run(GetWithJsonStringBody);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    #endregion

    #region Extraction and hooks on an empty body

    [Fact]
    public async Task Execute_NoContentResponseExtractingStatusCode_StoresTheStatusCode()
    {
        // Given
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(DeleteExtractingStatusCode);

        // Then
        outcome.Exception.Should().BeNull();
        outcome.Extracted("deletedStatus").Value<int>().Should().Be(204);
    }

    [Fact]
    public async Task Execute_NoContentResponseExtractingHeader_StoresTheHeaderValue()
    {
        // Given
        var noContent = StubResponse.NoContent with
        {
            Headers = new Dictionary<string, string> { ["X-Request-Id"] = "req-42" }
        };
        using var harness = new PipelineHarness(noContent);

        // When
        var outcome = await harness.Run(DeleteExtractingHeader);

        // Then
        outcome.Exception.Should().BeNull();
        outcome.Extracted("deletedRequestId").Value<string>().Should().Be("req-42");
    }

    [Fact]
    public async Task Execute_NoContentResponseExtractingBodyField_FailsNamingThePath()
    {
        // Given
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(DeleteExtractingBodyField);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("$.body.id").And.Contain("matched nothing");
    }

    [Fact]
    public async Task Execute_NoContentResponse_PassesJsonNullToTheAfterHook()
    {
        // Given
        var processor = new Mock<ITestProcessor>();
        var factory   = new Mock<ITestProcessorFactory>();
        factory.Setup(f => f.GetTestProcessor(It.IsAny<string>())).Returns(processor.Object);
        using var harness = new PipelineHarness(StubResponse.NoContent, processors: factory.Object);

        // When
        await harness.Run(DeleteWithoutBody);

        // Then
        processor.Verify(
            p => p.After(It.IsAny<TestApi>(), It.Is<JToken>(body => body.Type == JTokenType.Null)),
            Times.Once);
    }

    #endregion

    #region Saved responses

    [Fact]
    public async Task Execute_NoContentResponse_WritesNoResponseFile()
    {
        // Given
        using var folder  = new TempDirectory();
        using var harness = new PipelineHarness(StubResponse.NoContent, config => config.ApiResponseFolder = folder.FullPath);

        // When
        var outcome = await harness.Run(DeleteWithoutBody);

        // Then — a failed run writes nothing either, so the run must have passed
        outcome.Exception.Should().BeNull();
        folder.Files().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_JsonResponse_WritesResponseFile()
    {
        // Given
        using var folder  = new TempDirectory();
        using var harness = new PipelineHarness(new StubResponse(Body: JsonUser), config => config.ApiResponseFolder = folder.FullPath);

        // When
        var outcome = await harness.Run(GetWithBody);

        // Then
        outcome.Exception.Should().BeNull();
        var saved = folder.Files().Should().ContainSingle().Subject;
        Path.GetFileName(saved).Should().Be($"{outcome.TestName.ToLower()}.json");
        JToken.DeepEquals(JToken.Parse(File.ReadAllText(saved)), JToken.Parse(JsonUser)).Should().BeTrue();
    }

    #endregion

    #region JSON responses are unaffected

    [Fact]
    public async Task Execute_JsonResponseMatchingBody_Passes()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(Body: JsonUser));

        // When
        var outcome = await harness.Run(GetWithBody);

        // Then
        outcome.Exception.Should().BeNull();
    }

    [Fact]
    public async Task Execute_JsonResponseWithDifferentField_FailsWithFieldDiff()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(Body: """{"id":7,"name":"bob"}"""));

        // When
        var outcome = await harness.Run(GetWithBody);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("Response body mismatch:").And.Contain("name")
            .And.Contain("\"alice\"").And.Contain("\"bob\"");
    }

    [Fact]
    public async Task Execute_JsonNullLiteralResponseAndOmittedBody_Passes()
    {
        // Given — the literal null is a JSON body, not an empty one; it matched a null expectation before too
        using var harness = new PipelineHarness(new StubResponse(Body: "null"));

        // When
        var outcome = await harness.Run(GetWithoutBody);

        // Then
        outcome.Exception.Should().BeNull();
    }

    [Fact]
    public async Task Execute_JsonNullLiteralResponseAndObjectBody_ReportsDiffNotEmptyBody()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(Body: "null"));

        // When
        var outcome = await harness.Run(GetWithBody);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("Response body mismatch:").And.NotContain("response body was empty");
    }

    #endregion
}
