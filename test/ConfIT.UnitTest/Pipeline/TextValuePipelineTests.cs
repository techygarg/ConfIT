using System.Globalization;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     Values that must stay the text they were sent as: ISO dates (never turned into Date tokens), numbers under a
///     comma-decimal culture, JSON labelled as text, and array elements a semantic matcher addresses.
/// </summary>
public class TextValuePipelineTests
{
    private static PipelineHarness Answering(string body, string contentType = "application/json") =>
        new(new StubResponse(HttpStatusCode.OK, body, contentType));

    #region Request values as written

    [Fact]
    public async Task Run_BooleanParamAndHeader_AreSentAsWrittenInLowerCase()
    {
        // Given
        using var harness = Answering("{}");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request:
                  method: GET
                  path: /api/thing
                  params: { active: true }
                  headers: { X-Flag: false }
                response: { statusCode: 200, body: {} }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var request = harness.Requests.Single();
        request.Uri.Query.Should().Be("?active=true");
        request.Headers["X-Flag"].Should().Be("false");
    }

    [Fact]
    public async Task Run_BooleanVariableInsideAString_IsWrittenInLowerCase()
    {
        // Given
        using var harness = Answering("{}");

        // When
        var outcome = await harness.Run("""
            Check:
              vars: { flag: true }
              api:
                request: { method: GET, path: "/api/thing?flag={{flag}}" }
                response: { statusCode: 200, body: {} }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.Requests.Single().Uri.Query.Should().Be("?flag=true");
    }

    [Fact]
    public async Task Run_ExpectedBooleanHeaderValue_MatchesTheLowerCaseText()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, "{}",
            Headers: new Dictionary<string, string> { ["X-Cached"] = "true" }));

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response: { statusCode: 200, body: {}, headers: { X-Cached: true } }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_ContentTypeHeaderOnTheRequest_IsTheBodysContentType()
    {
        // Given
        using var harness = Answering("{}");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request:
                  method: POST
                  path: /api/thing
                  headers: { Content-Type: "application/graphql+json; charset=utf-8" }
                  body: { query: "{ users { id } }" }
                response: { statusCode: 200, body: {} }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.Requests.Single().Headers["Content-Type"].Should().Be("application/graphql+json; charset=utf-8");
    }

    #endregion

    #region ISO dates stay text

    [Fact]
    public async Task Run_IsoDateWithTextAssertions_Passes()
    {
        // Given
        using var harness = Answering("""{"createdAt":"2026-01-15T10:30:00Z"}""");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response:
                  statusCode: 200
                  body: {}
                  matcher:
                    assert:
                      - { path: $.body.createdAt, startsWith: "2026-01", contains: "T10:30", matches: "^2026-01-15T10:30:00Z$" }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_IsoDateWithSemanticStartsWith_Passes()
    {
        // Given
        using var harness = Answering("""{"createdAt":"2026-01-15T10:30:00Z"}""");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response:
                  statusCode: 200
                  body: {}
                  matcher:
                    semantic: { createdAt: "startsWith(2026-01-15T)" }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_IsoDateInExpectedAndActualBody_ComparesEqual()
    {
        // Given
        using var harness = Answering("""{"createdAt":"2026-01-15T10:30:00Z"}""");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response:
                  statusCode: 200
                  body: { createdAt: "2026-01-15T10:30:00Z" }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_IsoDateVarInsideAPath_SendsTheDateAsWritten()
    {
        // Given
        using var harness = Answering("{}");

        // When
        var outcome = await harness.Run("""
            Check:
              vars: { from: "2026-01-15T10:30:00Z" }
              api:
                request: { method: GET, path: "/api/search?from={{from}}" }
                response: { statusCode: 200, body: {} }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.Requests.Single().Uri.ToString().Should().Contain("from=2026-01-15T10:30:00Z");
    }

    #endregion

    #region Culture

    [Fact]
    public async Task Run_DecimalUnderGermanCulture_MatchesAndOneOfSeeAPoint()
    {
        // Given — de-DE writes 1.5 as "1,5"
        using var harness = Answering("""{"price":1.5,"rate":1.5,"ratio":1.5}""");
        var culture       = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");

        try
        {
            // When
            var outcome = await harness.Run("""
                Check:
                  api:
                    request: { method: GET, path: /api/thing }
                    response:
                      statusCode: 200
                      body: {}
                      matcher:
                        assert: [{ path: $.body.price, matches: '^\d+\.\d+$' }]
                        semantic: { rate: "oneOf(1.5,2.5)" }
                        pattern: { ratio: '^1\.5$' }
                """);

            // Then
            outcome.Passed.Should().BeTrue(outcome.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    #endregion

    #region JSON labelled as text

    [Theory]
    [InlineData("text/json")]
    [InlineData("text/plain; charset=utf-8")]
    public async Task Run_JsonObjectServedAsTextType_ComparesTheBody(string contentType)
    {
        // Given
        using var harness = Answering("""{"id":1}""", contentType);

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response: { statusCode: 200, body: { id: 1 } }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_JsonObjectServedAsTextPlainWithOnlyBodyText_Passes()
    {
        // Given
        using var harness = Answering("""{"id":1}""", "text/plain");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response: { statusCode: 200, bodyText: '{"id":1}' }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_XmlWithDoctype_SaysTheDoctypeIsNotAllowed()
    {
        // Given
        using var harness = Answering("<!DOCTYPE user><user><id>7</id></user>", "application/xml");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response: { statusCode: 200, body: { user: { id: "7" } } }
            """);

        // Then
        outcome.Message.Should().Contain("declares a DOCTYPE, which is not allowed").And.NotContain("not well-formed");
    }

    #endregion

    #region Semantic matchers on array elements

    [Fact]
    public async Task Run_SemanticMatchersOnArrayElements_ChecksEachElementByItsIndex()
    {
        // Given
        using var harness = Answering("""{"items":["a","b"]}""");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response:
                  statusCode: 200
                  body: { items: [any, any] }
                  matcher:
                    semantic: { "items[0]": "oneOf(a)", "items[1]": "oneOf(b)" }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_SemanticMatcherOnArrayElementThatFails_ReportsTheFailure()
    {
        // Given
        using var harness = Answering("""{"items":["a","b"]}""");

        // When
        var outcome = await harness.Run("""
            Check:
              api:
                request: { method: GET, path: /api/thing }
                response:
                  statusCode: 200
                  body: { items: [any, any] }
                  matcher:
                    semantic: { "items[0]": "oneOf(a)", "items[1]": "oneOf(c)" }
            """);

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("field 'items[1]' [oneOf(c)]").And.NotContain("items[0]");
    }

    #endregion

    #region Variables in matchers

    [Fact]
    public async Task Run_VariableInSemanticParameterAndPattern_IsInjected()
    {
        // Given
        using var harness = Answering("""{"greeting":"Hello, Alice","code":"A-17"}""");

        // When
        var outcome = await harness.Run("""
            Check:
              vars: { name: Alice, prefix: A }
              api:
                request: { method: GET, path: /api/thing }
                response:
                  statusCode: 200
                  body: {}
                  matcher:
                    semantic: { greeting: "contains({{name}})" }
                    pattern: { code: '^{{prefix}}-\d+$' }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    #endregion
}
