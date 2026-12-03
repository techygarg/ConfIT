using ConfIT.Config;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>Text and XML responses, and bodies that contradict their label, through the real <see cref="BaseTest" /> pipeline.</summary>
public class NonJsonBodyPipelineTests
{
    private const string Xml = "<user><id>7</id><name>Alice</name></user>";

    private static PipelineHarness Answering(string body, string? contentType, HttpStatusCode status = HttpStatusCode.OK,
        Action<SuiteConfig>? configure = null, ITestProcessorFactory? processors = null) =>
        new(new StubResponse(status, body, contentType), configure, processors);

    private static string Definition(string response, int statusCode = 200) => $$"""
        { "Check": { "api": {
            "request": { "method": "GET", "path": "/api/thing" },
            "response": { "statusCode": {{statusCode}}{{response}} } } } }
        """;

    #region Text

    [Fact]
    public async Task Run_TextResponseAndBodyTextMatches_Passes()
    {
        // Given
        using var harness = Answering("OK", "text/plain");

        // When
        var outcome = await harness.Run(Definition(""", "bodyText": "OK" """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_TextResponseAndTheSameTextAsABody_Passes()
    {
        // Given
        using var harness = Answering("OK", "text/plain");

        // When
        var outcome = await harness.Run(Definition(""", "body": "OK" """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_BodyTextDiffersInCase_FailsShowingExpectedAndActual()
    {
        // Given
        using var harness = Answering("OK", "text/plain");

        // When
        var outcome = await harness.Run(Definition(""", "bodyText": "ok" """));

        // Then
        outcome.Message.Should().Contain("bodyText mismatch").And.Contain("\"ok\"").And.Contain("\"OK\"");
    }

    [Fact]
    public async Task Run_AssertContainsOnBodyText_Passes()
    {
        // Given
        using var harness = Answering("service is OK today", "text/plain");

        // When
        var outcome = await harness.Run(Definition(""", "matcher": { "assert": [ { "path": "$.bodyText", "contains": "OK" } ] } """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_ExtractFromABodyAndFromBodyText_StoreTheText()
    {
        // Given
        using var harness = Answering("OK", "text/plain");

        // When
        var outcome = await harness.Run(Definition(
            """, "bodyText": "OK", "extract": { "healthMsgBody": "$.body", "healthMsgText": "$.bodyText" } """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        outcome.Extracted("healthMsgBody").Value<string>().Should().Be("OK");
        outcome.Extracted("healthMsgText").Value<string>().Should().Be("OK");
    }

    [Fact]
    public async Task Run_TextAgainstAJsonObjectExpectation_SaysAJsonBodyWasExpectedAndTheResponseWasText()
    {
        // Given
        using var harness = Answering("OK", "text/plain");

        // When
        var outcome = await harness.Run(Definition(""", "body": { "ok": true } """));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("a JSON body was expected, but the response was text").And.Contain("text/plain");
    }

    [Fact]
    public async Task Run_TextAgainstAJsonObjectAndAWrongStatus_ReportsBothInOneFailure()
    {
        // Given
        using var harness = Answering("OK", "text/plain");

        // When
        var outcome = await harness.Run(Definition(""", "body": { "ok": true } """, statusCode: 201));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>().Which.Failures.Should().HaveCount(2);
        outcome.Message.Should().Contain("Status code:").And.Contain("a JSON body was expected");
    }

    [Fact]
    public async Task Run_TextWithNothingStatedAboutIt_KeepsTheEmptyBodyDefault()
    {
        // Given
        using var harness = Answering("OK", "text/plain");

        // When
        var outcome = await harness.Run(Definition(""));

        // Then
        outcome.Message.Should().Contain("expected an empty body");
    }

    #endregion

    #region XML

    [Fact]
    public async Task Run_XmlResponse_IsAssertedThroughItsConvertedJson()
    {
        // Given
        using var harness = Answering(Xml, "application/xml");

        // When
        var outcome = await harness.Run(Definition(""", "matcher": { "assert": [ { "path": "$.body.user.name", "eq": "Alice" } ] } """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_XmlResponseWithAJsonBodyExpectation_ComparesTheConvertedObject()
    {
        // Given
        using var harness = Answering(Xml, "application/xml");

        // When
        var outcome = await harness.Run(Definition(""", "body": { "user": { "id": "7", "name": "Alice" } } """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_BodyTextEqualToTheRawXml_PassesAndOtherWhitespaceFails()
    {
        // Given
        using var harness = Answering(Xml, "application/xml");

        // When
        var exact   = await harness.Run(Definition($$""", "bodyText": "{{Xml}}" """));
        var spaced  = await harness.Run(Definition(""", "bodyText": "<user>\n  <id>7</id><name>Alice</name></user>" """));

        // Then
        exact.Passed.Should().BeTrue(exact.Message);
        spaced.Message.Should().Contain("bodyText mismatch");
    }

    [Theory]
    [InlineData("text/xml")]
    [InlineData("application/soap+xml; charset=utf-8")]
    public async Task Run_OtherXmlContentTypes_AreXml(string contentType)
    {
        // Given
        using var harness = Answering(Xml, contentType);

        // When
        var outcome = await harness.Run(Definition(""", "matcher": { "assert": [ { "path": "$.body.user.id", "eq": "7" } ] } """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_CountOnXmlItemThatOccursOnceOrTwice_FailsForOnceAndPassesForTwice()
    {
        // Given
        using var single   = Answering("<root><item><sku>A1</sku></item></root>", "application/xml");
        using var repeated = Answering("<root><item><sku>A1</sku></item><item><sku>B2</sku></item></root>", "application/xml");
        var count2 = Definition(""", "matcher": { "assert": [ { "path": "$.body.root.item", "count": 2 } ] } """);

        // When
        var singleOutcome   = await single.Run(count2);
        var repeatedOutcome = await repeated.Run(count2);

        // Then
        singleOutcome.Message.Should().Contain("count applies to an array");
        repeatedOutcome.Passed.Should().BeTrue(repeatedOutcome.Message);
    }

    #endregion

    #region Mislabelled or malformed

    [Fact]
    public async Task Run_JsonLabelOnAnHtmlPage_FailsWithAVerificationFailureNamingTheContentType()
    {
        // Given
        using var harness = Answering("<html>Bad Gateway</html>", "application/json");

        // When
        var outcome = await harness.Run(Definition(""", "body": {} """));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("response body is not JSON").And.Contain("application/json")
            .And.Contain("<html>Bad Gateway</html>");
    }

    [Fact]
    public async Task Run_MalformedXml_FailsNamingTheContentTypeAndShowingTheStartOfTheBody()
    {
        // Given
        using var harness = Answering("<user><id>7</user>", "application/xml");

        // When
        var outcome = await harness.Run(Definition(""", "body": {} """));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("response body is not valid XML").And.Contain("application/xml").And.Contain("<user><id>7</user>");
    }

    #endregion

    #region Saving and processors

    [Fact]
    public async Task Run_PassingTextXmlAndJsonResponses_AreSavedWithTheirOwnExtension()
    {
        // Given
        using var folder = new TempDirectory();
        void Configure(SuiteConfig config) => config.ApiResponseFolder = folder.FullPath;

        using var text = Answering("OK", "text/plain", configure: Configure);
        using var xml  = Answering(Xml, "application/xml", configure: Configure);
        using var json = Answering("""{ "a": 1 }""", "application/json", configure: Configure);

        // When
        var results = new[]
        {
            await text.Run(Definition(""", "bodyText": "OK" """)),
            await xml.Run(Definition($$""", "bodyText": "{{Xml}}" """)),
            await json.Run(Definition(""", "body": { "a": 1 } """))
        };

        // Then
        results.Should().OnlyContain(outcome => outcome.Passed, string.Join("; ", results.Select(r => r.Message)));
        var files = folder.Files().Select(Path.GetFileName).ToList();
        files.Should().ContainSingle(name => name!.EndsWith(".txt")).And.ContainSingle(name => name!.EndsWith(".xml"))
            .And.ContainSingle(name => name!.EndsWith(".json"));
        File.ReadAllText(folder.Files().Single(file => file.EndsWith(".txt"))).Should().Be("OK");
        File.ReadAllText(folder.Files().Single(file => file.EndsWith(".xml"))).Should().Be(Xml);
    }

    private sealed class Recorder : ITestProcessor, ITestProcessorFactory
    {
        public List<JToken> Received { get; } = new();
        public ITestProcessor GetTestProcessor(string testName) => this;
        public void Before(TestApi testApi) { }
        public void After(TestApi testApi, JToken actualResponse) => Received.Add(actualResponse);
    }

    [Fact]
    public async Task Run_ProcessorAfterATextAndAnXmlResponse_ReceivesAStringAndTheConvertedObject()
    {
        // Given
        var recorder = new Recorder();
        using var text = Answering("OK", "text/plain", processors: recorder);
        using var xml  = Answering(Xml, "application/xml", processors: recorder);

        // When
        await text.Run(Definition(""", "bodyText": "OK" """));
        await xml.Run(Definition($$""", "bodyText": "{{Xml}}" """));

        // Then
        recorder.Received[0].Should().BeOfType<JValue>().Which.Value<string>().Should().Be("OK");
        recorder.Received[1].Should().BeOfType<JObject>().Which["user"]!["name"]!.Value<string>().Should().Be("Alice");
    }

    #endregion

    #region JSON suites are unaffected

    [Theory]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("application/problem+json")]
    [InlineData(null)]
    public async Task Run_JsonBodyWithAJsonOrMissingContentType_IsComparedAsJson(string? contentType)
    {
        // Given
        using var harness = Answering("""{ "id": 1 }""", contentType);

        // When
        var outcome = await harness.Run(Definition(""", "body": { "id": 1 } """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_NoContentTypeAndTheTextOk_IsTextAndRaisesNoParserException()
    {
        // Given
        using var harness = Answering("OK", null);

        // When
        var outcome = await harness.Run(Definition(""", "bodyText": "OK" """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    #endregion
}
