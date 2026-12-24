namespace ConfIT.UnitTest.Matching;

public class ResponseVerifierTests
{
    // The call shape only: the actual side, the expected body, and the test's status code and matcher.
    private static IReadOnlyList<string> Verify(
        int actualStatus, int expectedStatus, JToken actualBody, JToken? expectedBody, Matcher? matcher = null,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? custom = null) =>
        ResponseVerifier.Verify(
            new ActualResponse(actualStatus, actualBody, ResponseHeaders.From(new HttpResponseMessage()), ResponseBodyInfo.TextOf(actualBody)), expectedBody,
            new HttpTestResponse { StatusCode = expectedStatus, Matcher = matcher }, custom);

    private static readonly JToken Alice = JToken.Parse("{'name': 'alice'}");

    [Fact]
    public void Verify_StatusAndBodyMatch_ReturnsNoFailures()
    {
        // When
        var failures = Verify(201, 201, Alice, Alice.DeepClone());

        // Then
        failures.Should().BeEmpty();
    }

    [Fact]
    public void Verify_WrongStatusAndDifferingBody_ReturnsTheStatusFailureThenTheBodyFailure()
    {
        // Given
        var expected = JToken.Parse("{'name': 'bob'}");

        // When
        var failures = Verify(400, 201, Alice, expected);

        // Then
        failures.Should().HaveCount(2);
        failures[0].Should().Be("Status code: expected 201 (Created), but the response was 400 (BadRequest)");
        failures[1].Should().Contain("Response body mismatch:").And.Contain("alice").And.Contain("bob");
    }

    [Fact]
    public void Verify_WrongStatusAndMatchingBody_ReturnsOnlyTheStatusFailure()
    {
        // When
        var failures = Verify(500, 200, Alice, Alice.DeepClone());

        // Then
        failures.Should().Equal("Status code: expected 200 (OK), but the response was 500 (InternalServerError)");
    }

    [Fact]
    public void Verify_StatusCodeWithoutAName_IsShownAsANumber()
    {
        // When
        var failures = Verify(200, 299, Alice, Alice.DeepClone());

        // Then
        failures.Should().Equal("Status code: expected 299, but the response was 200 (OK)");
    }

    [Fact]
    public void Verify_WrongStatusAndAnEmptyBodyThatShouldHaveContent_ReportsBoth()
    {
        // When
        var failures = Verify(204, 200, JValue.CreateNull(), Alice);

        // Then
        failures.Should().HaveCount(2);
        failures[0].Should().StartWith("Status code: expected 200 (OK)");
        failures[1].Should().Contain("Response body mismatch:");
    }
}
