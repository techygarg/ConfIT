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

    private static string Definition(int statusCode, string? body = null, string? matcher = null)
    {
        var response = new JObject { ["statusCode"] = statusCode };
        if (body is not null) response["body"] = JToken.Parse(body);
        if (matcher is not null) response["matcher"] = JToken.Parse(matcher);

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
}
