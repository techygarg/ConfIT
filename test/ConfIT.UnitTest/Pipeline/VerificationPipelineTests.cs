using ConfIT.Config;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     What a test run reports when a response does not satisfy its test definition, through the real
///     <see cref="BaseTest" /> pipeline. The outcome of each case — which responses pass and which fail, and the
///     message fragments an author relies on to find the cause — is the contract of the verification path.
/// </summary>
public class VerificationPipelineTests
{
    private static PipelineHarness Responding(HttpStatusCode status, string body, Action<SuiteConfig>? configure = null) =>
        new(new StubResponse(status, body), configure);

    private static string Definition(int statusCode, string? body = null, string? matcher = null, string? headers = null)
    {
        var response = new JObject { ["statusCode"] = statusCode };
        if (body is not null) response["body"] = JToken.Parse(body);
        if (matcher is not null) response["matcher"] = JToken.Parse(matcher);
        if (headers is not null) response["headers"] = JToken.Parse(headers);

        return new JObject
        {
            ["Verify"] = new JObject
            {
                ["api"] = new JObject
                {
                    ["request"] = new JObject { ["method"] = "GET", ["path"] = "/api/thing" },
                    ["response"] = response
                }
            }
        }.ToString();
    }

    #region Outcomes the verification path preserves

    [Fact]
    public async Task Run_StatusAndBodyMatch_Passes()
    {
        // Given
        using var harness = Responding(HttpStatusCode.Created, """{ "name": "alice" }""");

        // When
        var outcome = await harness.Run(Definition(201, """{ "name": "alice" }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_WrongStatusCodeAndMatchingBody_FailsNamingBothStatusCodes()
    {
        // Given
        using var harness = Responding(HttpStatusCode.BadRequest, """{ "name": "alice" }""");

        // When
        var outcome = await harness.Run(Definition(201, """{ "name": "alice" }"""));

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("201").And.Contain("400");
    }

    [Fact]
    public async Task Run_DifferingBodyField_FailsNamingTheFieldAndBothValues()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "name": "alice" }""");

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "bob" }"""));

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("Response body mismatch:")
            .And.Contain("name").And.Contain("alice").And.Contain("bob");
    }

    [Fact]
    public async Task Run_SemanticMatcherFails_FailsNamingTheFieldAndTheMatcher()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "id": "not-a-uuid" }""");

        // When
        var outcome = await harness.Run(Definition(200, "{}", """{ "semantic": { "id": "isUuid" } }"""));

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("field 'id' [isUuid]").And.Contain("not-a-uuid");
    }

    [Fact]
    public async Task Run_SemanticMatcherPasses_LeavesTheFieldOutOfTheComparison()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK,
            """{ "id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "name": "alice" }""");

        // When
        var outcome = await harness.Run(
            Definition(200, """{ "name": "alice" }""", """{ "semantic": { "id": "isUuid" } }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_SemanticMatcherOnAFieldTheResponseLacks_Fails()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "name": "alice" }""");

        // When
        var outcome = await harness.Run(
            Definition(200, """{ "name": "alice" }""", """{ "semantic": { "id": "isUuid" } }"""));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("field 'id' was absent from the response");
    }

    [Fact]
    public async Task Run_CustomMatcherFails_FailsWithItsReason()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "code": "ABCDEFG" }""", config =>
            config.CustomMatchers["isShort"] = (value, _) =>
                value.ToString().Length <= 3 ? null : $"'{value}' is longer than 3 characters");

        // When
        var outcome = await harness.Run(Definition(200, "{}", """{ "semantic": { "code": "isShort" } }"""));

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("field 'code' [isShort]").And.Contain("longer than 3 characters");
    }

    [Fact]
    public async Task Run_PatternMatches_Passes()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "ref": "A-123", "name": "alice" }""");

        // When
        var outcome = await harness.Run(
            Definition(200, """{ "name": "alice" }""", """{ "pattern": { "ref": "^A-\\d+$" } }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_PatternDoesNotMatch_FailsNamingTheFieldAndItsValue()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "ref": "oops", "name": "alice" }""");

        // When
        var outcome = await harness.Run(
            Definition(200, """{ "name": "alice" }""", """{ "pattern": { "ref": "^A-\\d+$" } }"""));

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Message.Should().Contain("ref").And.Contain("oops");
    }

    [Fact]
    public async Task Run_PatternAddressesAFieldTheResponseLacks_Passes()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "name": "alice" }""");

        // When
        var outcome = await harness.Run(
            Definition(200, """{ "name": "alice" }""", """{ "pattern": { "ref": "^A-\\d+$" } }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_WildcardPatternOverAnEmptyArray_Passes()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "errors": [] }""");

        // When
        var outcome = await harness.Run(
            Definition(200, """{ "errors": [] }""", """{ "pattern": { "errors__*__path": "^/.+$" } }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_IgnoredFieldDiffers_PassesWithoutComparingIt()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "name": "alice", "createdAt": "now" }""");

        // When
        var outcome = await harness.Run(
            Definition(200, """{ "name": "alice", "createdAt": "then" }""", """{ "ignore": [ "createdAt" ] }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_UnknownSemanticMatcher_ThrowsBeforeTheRequestIsSent()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, "{}");

        // When
        var outcome = await harness.Run(Definition(200, "{}", """{ "semantic": { "id": "isWeird" } }"""));

        // Then
        outcome.Exception.Should().BeOfType<ArgumentException>();
        outcome.Message.Should().Contain("isWeird");
        harness.CallCount.Should().Be(0);
    }

    #endregion

    #region Every failure is reported

    [Fact]
    public async Task Run_WrongStatusAndDifferingBody_ThrowsOneExceptionListingBoth()
    {
        // Given
        using var harness = Responding(HttpStatusCode.BadRequest, """{ "name": "alice" }""");

        // When
        var outcome = await harness.Run(Definition(201, """{ "name": "bob" }"""));

        // Then
        var exception = outcome.Exception.Should().BeOfType<ConfITAssertionException>().Subject;
        exception.Failures.Should().HaveCount(2);
        exception.Failures[0].Should().Be("Status code: expected 201 (Created), but the response was 400 (BadRequest)");
        exception.Failures[1].Should().Contain("Response body mismatch:").And.Contain("alice").And.Contain("bob");
        outcome.Message.Should().StartWith("2 verification failures:");
    }

    [Fact]
    public async Task Run_TwoSemanticMatchersFail_ListsBothInOneMessage()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "id": "not-a-uuid", "email": "nope" }""");

        // When
        var outcome = await harness.Run(
            Definition(200, "{}", """{ "semantic": { "id": "isUuid", "email": "isEmail" } }"""));

        // Then
        outcome.Message.Should().Contain("1. field 'id' [isUuid]").And.Contain("2. field 'email' [isEmail]");
    }

    [Fact]
    public async Task Run_StatusSemanticPatternAndBodyAllWrong_ListsEachOnce()
    {
        // Given
        using var harness = Responding(HttpStatusCode.InternalServerError,
            """{ "id": "not-a-uuid", "ref": "oops", "name": "bob" }""");

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "alice" }""",
            """{ "semantic": { "id": "isUuid" }, "pattern": { "ref": "^A-\\d+$" } }"""));

        // Then
        var failures = outcome.Exception.Should().BeOfType<ConfITAssertionException>().Subject.Failures;
        failures.Should().HaveCount(4);
        failures[0].Should().StartWith("Status code:");
        failures[1].Should().Contain("field 'id' [isUuid]");
        failures[2].Should().Contain("field 'ref' [pattern");
        failures[3].Should().Contain("alice").And.Contain("bob").And.NotContain("oops").And.NotContain("not-a-uuid");
    }

    [Fact]
    public async Task Run_OneFailure_MessageIsTheFailureAlone()
    {
        // Given
        using var harness = Responding(HttpStatusCode.OK, """{ "name": "alice" }""");

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "bob" }"""));

        // Then
        var exception = outcome.Exception.Should().BeOfType<ConfITAssertionException>().Subject;
        exception.Failures.Should().ContainSingle();
        exception.Message.Should().Be(exception.Failures[0]).And.StartWith(exception.Failures[0]);
        exception.Message.Should().NotContain("verification failure");
    }

    [Fact]
    public async Task Run_WrongStatusAndEmptyBodyWhereOneWasExpected_ReportsBothWithTheExistingBodyMessage()
    {
        // Given
        using var harness = new PipelineHarness(StubResponse.NoContent);

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "alice" }"""));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("Status code: expected 200 (OK), but the response was 204 (NoContent)")
            .And.Contain("response body was empty");
    }

    [Fact]
    public async Task Run_LongTextValuesDiffer_ShowsBothFullValues()
    {
        // Given
        const string actualText   = "The quick brown fox jumps over the lazy dog, and then keeps running far away";
        const string expectedText = "The quick brown cat jumps over the lazy dog, and then keeps running far away";
        using var harness = Responding(HttpStatusCode.OK, $$"""{ "note": "{{actualText}}" }""");

        // When
        var outcome = await harness.Run(Definition(200, $$"""{ "note": "{{expectedText}}" }"""));

        // Then
        outcome.Message.Should().Contain(actualText).And.Contain(expectedText);
    }

    #endregion

    #region Response headers

    private static PipelineHarness WithHeaders(params (string Name, string Value)[] headers) =>
        new(new StubResponse(HttpStatusCode.Created, """{ "name": "alice" }""",
            Headers: headers.ToDictionary(header => header.Name, header => header.Value)));

    private static string Created(string? headers = null, string? matcher = null) =>
        Definition(201, """{ "name": "alice" }""", matcher, headers);

    [Fact]
    public async Task Run_ListedHeaderMatches_Passes()
    {
        // Given
        using var harness = WithHeaders(("Location", "/api/user/42"));

        // When
        var outcome = await harness.Run(Created("""{ "location": "/api/user/42" }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_ListedHeaderIsWrong_FailsWithOnlyTheHeaderProblem()
    {
        // Given
        using var harness = WithHeaders(("Location", "/api/other"));

        // When
        var outcome = await harness.Run(Created("""{ "Location": "/api/user/42" }"""));

        // Then
        var exception = outcome.Exception.Should().BeOfType<ConfITAssertionException>().Subject;
        exception.Failures.Should().Equal("Header 'Location': expected '/api/user/42', but the response had '/api/other'");
    }

    [Fact]
    public async Task Run_StatusBodyAndHeaderAllWrong_ListsStatusThenHeaderThenBody()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, """{ "name": "bob" }""",
            Headers: new Dictionary<string, string> { ["Location"] = "/api/other" }));

        // When
        var outcome = await harness.Run(Created("""{ "Location": "/api/user/42" }"""));

        // Then
        var failures = outcome.Exception.Should().BeOfType<ConfITAssertionException>().Subject.Failures;
        failures.Should().HaveCount(3);
        failures[0].Should().StartWith("Status code:");
        failures[1].Should().StartWith("Header 'Location'");
        failures[2].Should().Contain("Response body mismatch:").And.Contain("alice").And.Contain("bob");
    }

    [Fact]
    public async Task Run_ExpectedHeaderIsMissing_NamesItAndSaysItWasNotPresent()
    {
        // Given
        using var harness = WithHeaders();

        // When
        var outcome = await harness.Run(Created("""{ "Location": "/api/user/42" }"""));

        // Then
        outcome.Message.Should().Contain("Header 'Location'").And.Contain("did not carry this header");
    }

    [Fact]
    public async Task Run_NullHeaderExpectationAndTheHeaderIsPresent_FailsNamingTheValue()
    {
        // Given
        using var harness = WithHeaders(("X-Powered-By", "ASP.NET"));

        // When
        var outcome = await harness.Run(Created("""{ "X-Powered-By": null }"""));

        // Then
        outcome.Message.Should().Contain("Header 'X-Powered-By': expected it to be absent").And.Contain("ASP.NET");
    }

    [Fact]
    public async Task Run_NullHeaderExpectationAndTheHeaderIsAbsent_Passes()
    {
        // Given
        using var harness = WithHeaders(("Location", "/api/user/42"));

        // When
        var outcome = await harness.Run(Created("""{ "X-Powered-By": null }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_ContentTypeWithoutParameters_ComparesTheMediaTypeOfTheContentHeader()
    {
        // Given — the stub sends Content-Type: application/json; charset=utf-8 as a content header
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.Created, """{ "name": "alice" }"""));

        // When
        var passing = await harness.Run(Created("""{ "Content-Type": "application/json" }"""));
        var failing = await harness.Run(Created("""{ "Content-Type": "text/plain" }"""));

        // Then
        passing.Passed.Should().BeTrue(passing.Message);
        failing.Message.Should().Contain("expected media type 'text/plain', but the response had 'application/json'");
    }

    [Fact]
    public async Task Run_ExpectedHeaderUsesAVariable_IsInjectedBeforeTheComparison()
    {
        // Given
        using var harness = WithHeaders(("Location", "/api/user/42"));
        const string definition = """
            Verify:
              vars:
                id: "{{$randomInt(42,42)}}"
              api:
                request:
                  method: GET
                  path: /api/thing
                response:
                  statusCode: 201
                  headers:
                    Location: "/api/user/{{id}}"
                  body:
                    name: alice
            """;

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_NoHeadersListed_IgnoresTheHeadersTheResponseCarries()
    {
        // Given
        using var harness = WithHeaders(("Location", "/api/user/42"), ("X-Anything", "goes"));

        // When
        var outcome = await harness.Run(Created());

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_HeaderPatternMatchesAndDoesNot_PassesAndFailsNamingThePattern()
    {
        // Given
        using var harness = WithHeaders(("Location", "/api/user/42"));
        const string matching    = """{ "headers": { "pattern": { "Location": "^/api/user/\\d+$" } } }""";
        const string notMatching = """{ "headers": { "pattern": { "Location": "^/api/other/\\d+$" } } }""";

        // When
        var passing = await harness.Run(Created(matcher: matching));
        var failing = await harness.Run(Created(matcher: notMatching));

        // Then
        passing.Passed.Should().BeTrue(passing.Message);
        failing.Message.Should().Contain("Header 'Location' [pattern ^/api/other/\\d+$]: value '/api/user/42' does not match");
    }

    [Fact]
    public async Task Run_HeaderSemanticMatcherFails_NamesTheHeaderAndTheMatcher()
    {
        // Given
        using var harness = WithHeaders(("X-Request-Id", "not-a-uuid"));

        // When
        var outcome = await harness.Run(Created(matcher: """{ "headers": { "semantic": { "X-Request-Id": "isUuid" } } }"""));

        // Then
        outcome.Message.Should().Contain("Header 'X-Request-Id' [isUuid]:").And.Contain("not-a-uuid");
    }

    [Fact]
    public async Task Run_CustomMatcherUnderHeaders_IsApplied()
    {
        // Given
        using var harness = new PipelineHarness(
            new StubResponse(HttpStatusCode.Created, """{ "name": "alice" }""",
                Headers: new Dictionary<string, string> { ["X-Code"] = "ABCDEFG" }),
            config => config.CustomMatchers["isShort"] = (value, _) => value.ToString().Length <= 3 ? null : "too long");

        // When
        var outcome = await harness.Run(Created(matcher: """{ "headers": { "semantic": { "X-Code": "isShort" } } }"""));

        // Then
        outcome.Message.Should().Contain("Header 'X-Code' [isShort]: too long");
    }

    [Fact]
    public async Task Run_UnknownHeaderSemanticMatcher_ThrowsBeforeTheRequestIsSent()
    {
        // Given
        using var harness = WithHeaders();

        // When
        var outcome = await harness.Run(Created(matcher: """{ "headers": { "semantic": { "X-Code": "isWeird" } } }"""));

        // Then
        outcome.Exception.Should().BeOfType<ArgumentException>();
        outcome.Message.Should().Contain("isWeird");
        harness.CallCount.Should().Be(0);
    }

    #endregion

    #region Suite matcher defaults

    private static PipelineHarness WithSuiteDefaults(string body, string? mode = null, string? arrayOrder = null) =>
        new(new StubResponse(HttpStatusCode.OK, body), config =>
        {
            config.MatcherMode       = mode;
            config.MatcherArrayOrder = arrayOrder;
        });

    [Fact]
    public async Task Run_SuiteDefaultIsSubset_AppliesToATestThatSetsNoMode()
    {
        // Given
        using var harness = WithSuiteDefaults("""{ "id": 7, "name": "alice" }""", mode: "subset");

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "alice" }"""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_SuiteDefaultIsSubsetButTheTestSaysStrict_ComparesStrictly()
    {
        // Given
        using var harness = WithSuiteDefaults("""{ "id": 7, "name": "alice" }""", mode: "subset");

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "alice" }""", """{ "mode": "strict" }"""));

        // Then
        outcome.Message.Should().Contain("id");
    }

    [Fact]
    public async Task Run_SuiteDefaultIsAnyOrderButTheTestSaysOrdered_ComparesByPosition()
    {
        // Given
        using var harness = WithSuiteDefaults("[1, 2]", arrayOrder: "any");

        // When
        var anyOrder = await harness.Run(Definition(200, "[2, 1]"));
        var ordered  = await harness.Run(Definition(200, "[2, 1]", """{ "arrayOrder": "ordered" }"""));

        // Then
        anyOrder.Passed.Should().BeTrue(anyOrder.Message);
        ordered.Passed.Should().BeFalse();
    }

    [Fact]
    public async Task Run_NoSettingAnywhere_BehavesAsBefore()
    {
        // Given
        using var harness = WithSuiteDefaults("""{ "id": 7, "name": "alice" }""");

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "alice" }"""));

        // Then
        outcome.Passed.Should().BeFalse();
    }

    [Fact]
    public async Task Run_UnknownMatcherModeOnAHandBuiltDefinition_FailsBeforeTheRequestNamingTheKey()
    {
        // Given — a definition that did not come through TestReader, which would have rejected it on load
        using var harness = WithSuiteDefaults("{}");

        // When
        var outcome = await harness.Run(Definition(200, "{}", """{ "mode": "loose" }"""));

        // Then
        outcome.Exception.Should().BeOfType<InvalidDataException>();
        outcome.Message.Should().Contain("'matcher.mode' must be one of [strict, subset]");
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_SubsetStillReportsAWrongNamedField()
    {
        // Given
        using var harness = WithSuiteDefaults("""{ "id": 7, "name": "alice" }""", mode: "subset");

        // When
        var outcome = await harness.Run(Definition(200, """{ "name": "bob" }"""));

        // Then
        outcome.Message.Should().Contain("name").And.Contain("alice").And.Contain("bob");
    }

    #endregion

    #region Assertions

    private static string Asserting(string assertions, string expectedBody = "{}", string mode = "subset", int status = 200) =>
        Definition(status, expectedBody, $$"""{ "mode": "{{mode}}", "assert": {{assertions}} }""");

    private static PipelineHarness Answering(string body, params (string Name, string Value)[] headers) =>
        new(new StubResponse(HttpStatusCode.OK, body, Headers: headers.ToDictionary(h => h.Name, h => h.Value)));

    [Fact]
    public async Task Run_StartsWithOnABodyValueAndOnAHeader_Passes()
    {
        // Given
        using var harness = Answering("""{ "name": "Alice" }""", ("Location", "/api/user/42"));

        // When
        var outcome = await harness.Run(Asserting("""
            [ { "path": "$.body.name", "startsWith": "Al" },
              { "path": "$.headers.location", "startsWith": "/api/user/" } ]
            """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_EqWithAnExtractedNumber_ComparesWithTheNumberNotItsText()
    {
        // Given
        using var harness = Answering("""{ "id": 42 }""");
        const string definition = """
            Verify:
              vars:
                wanted: "{{$randomInt(42,42)}}"
              api:
                request: { method: GET, path: /api/thing }
                response:
                  statusCode: 200
                  body: {}
                  matcher:
                    mode: subset
                    assert:
                      - path: $.body.id
                        eq: "{{wanted}}"
            """;

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_TwoOperatorsAndTheSecondFails_NamesThatOperatorOnly()
    {
        // Given
        using var harness = Answering("""{ "age": 150 }""");

        // When
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.age", "gte": 1, "lt": 100 } ]"""));

        // Then
        outcome.Message.Should().Contain("Assert $.body.age lt 100").And.NotContain(" gte ");
    }

    [Fact]
    public async Task Run_InAndCountAndContains_Pass()
    {
        // Given
        using var harness = Answering("""{ "status": "done", "items": [1, 2, 3], "tags": ["user", "admin"] }""");

        // When
        var outcome = await harness.Run(Asserting("""
            [ { "path": "$.body.status", "in": ["done", "failed"] },
              { "path": "$.body.items", "count": 3 },
              { "path": "$.body.tags", "contains": "admin" } ]
            """));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_EachItemOlderThan18AndOneIsNot_IdentifiesTheItemAndTheValue()
    {
        // Given
        using var harness = Answering("""{ "items": [ { "age": 30 }, { "age": 17 } ] }""");

        // When
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.items[*].age", "each": true, "gt": 18 } ]"""));

        // Then
        outcome.Message.Should().Contain("(at $.body.items[1].age)").And.Contain("actual 17");
    }

    [Fact]
    public async Task Run_AssertedFieldIsClaimed_StrictModeDoesNotReportItAsUnexpected()
    {
        // Given
        using var harness = Answering("""{ "id": 42, "name": "Alice" }""");

        // When — strict, expected body without id
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.id", "gt": 0 } ]""", """{ "name": "Alice" }""", mode: "strict"));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_PlaceholderForAnAssertedField_IsNotComparedWithTheRealValue()
    {
        // Given
        using var harness = Answering("""{ "id": 42, "name": "Alice" }""");

        // When
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.id", "gt": 0 } ]""", """{ "id": 0, "name": "Alice" }""", mode: "strict"));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_FailingAssertionOnAClaimedField_IsListedOnceAndTheFieldIsNotAlsoUnexpected()
    {
        // Given
        using var harness = Answering("""{ "id": 42, "name": "Alice" }""");

        // When
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.id", "gt": 100 } ]""", """{ "name": "Alice" }""", mode: "strict"));

        // Then
        var failures = outcome.Exception.Should().BeOfType<ConfITAssertionException>().Subject.Failures;
        failures.Should().ContainSingle().Which.Should().Contain("Assert $.body.id gt 100");
    }

    [Fact]
    public async Task Run_AssertionAndIgnoreOnTheSameField_PassesWithoutError()
    {
        // Given
        using var harness = Answering("""{ "id": 42, "name": "Alice" }""");
        var definition = Definition(200, """{ "name": "Alice" }""",
            """{ "ignore": ["id"], "assert": [ { "path": "$.body.id", "gt": 0 } ] }""");

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
    }

    [Fact]
    public async Task Run_HeaderAssertion_LeavesTheBodyComparisonAlone()
    {
        // Given
        using var harness = Answering("""{ "name": "Alice", "extra": 1 }""", ("Location", "/api/user/42"));

        // When — strict: the extra field must still fail
        var outcome = await harness.Run(Asserting(
            """[ { "path": "$.headers.location", "startsWith": "/api/" } ]""", """{ "name": "Alice" }""", mode: "strict"));

        // Then
        outcome.Message.Should().Contain("extra");
    }

    [Fact]
    public async Task Run_NumericOperatorOnText_FailsNamingTheTypeWithoutAnException()
    {
        // Given
        using var harness = Answering("""{ "name": "abc" }""");

        // When
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.name", "gt": 5 } ]"""));

        // Then
        outcome.Exception.Should().BeOfType<ConfITAssertionException>();
        outcome.Message.Should().Contain("the value is a string, not a number");
    }

    [Fact]
    public async Task Run_PathSelectingSeveralValuesWithoutEach_FailsWithAnErrorNamingPathAndCount()
    {
        // Given
        using var harness = Answering("""{ "items": [ { "age": 1 }, { "age": 2 } ] }""");

        // When
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.items[*].age", "gt": 0 } ]"""));

        // Then
        outcome.Exception.Should().BeOfType<InvalidOperationException>();
        outcome.Message.Should().Contain("'$.body.items[*].age' selected 2 values").And.Contain("each: true");
    }

    [Fact]
    public async Task Run_UnknownOperator_FailsBeforeTheRequestNamingItAndTheValidOnes()
    {
        // Given
        using var harness = Answering("{}");

        // When
        var outcome = await harness.Run(Asserting("""[ { "path": "$.body.name", "startWith": "A" } ]"""));

        // Then
        outcome.Exception.Should().BeOfType<ArgumentException>();
        outcome.Message.Should().Contain("Unknown assertion operator 'startWith'").And.Contain("startsWith");
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_StatusAssertionBodyAndHeader_AllReportedTogetherInOrder()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, """{ "id": 1, "name": "Alice" }""",
            Headers: new Dictionary<string, string> { ["Location"] = "/other" }));
        var definition = Definition(201, """{ "name": "Bob" }""",
            """{ "assert": [ { "path": "$.body.id", "eq": 2 } ] }""", """{ "Location": "/api/user/1" }""");

        // When
        var failures = (await harness.Run(definition)).Exception.Should().BeOfType<ConfITAssertionException>().Subject.Failures;

        // Then
        failures.Should().HaveCount(4);
        failures[0].Should().StartWith("Status code:");
        failures[1].Should().StartWith("Header 'Location'");
        failures[2].Should().StartWith("Assert $.body.id eq");
        failures[3].Should().Contain("Response body mismatch");
    }

    #endregion
}
