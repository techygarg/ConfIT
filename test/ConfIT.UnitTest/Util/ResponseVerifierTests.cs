namespace ConfIT.UnitTest.Util;

public class ResponseVerifierTests
{
    private static readonly JToken Alice = JToken.Parse("{'name': 'alice'}");

    [Fact]
    public void Verify_StatusAndBodyMatch_ReturnsNoFailures()
    {
        // When
        var failures = ResponseVerifier.Verify(201, 201, Alice, Alice.DeepClone(), null, null);

        // Then
        failures.Should().BeEmpty();
    }

    [Fact]
    public void Verify_WrongStatusAndDifferingBody_ReturnsTheStatusFailureThenTheBodyFailure()
    {
        // Given
        var expected = JToken.Parse("{'name': 'bob'}");

        // When
        var failures = ResponseVerifier.Verify(400, 201, Alice, expected, null, null);

        // Then
        failures.Should().HaveCount(2);
        failures[0].Should().Be("Status code: expected 201 (Created), but the response was 400 (BadRequest)");
        failures[1].Should().Contain("Response body mismatch:").And.Contain("alice").And.Contain("bob");
    }

    [Fact]
    public void Verify_WrongStatusAndMatchingBody_ReturnsOnlyTheStatusFailure()
    {
        // When
        var failures = ResponseVerifier.Verify(500, 200, Alice, Alice.DeepClone(), null, null);

        // Then
        failures.Should().Equal("Status code: expected 200 (OK), but the response was 500 (InternalServerError)");
    }

    [Fact]
    public void Verify_StatusCodeWithoutAName_IsShownAsANumber()
    {
        // When
        var failures = ResponseVerifier.Verify(200, 299, Alice, Alice.DeepClone(), null, null);

        // Then
        failures.Should().Equal("Status code: expected 299, but the response was 200 (OK)");
    }

    [Fact]
    public void Verify_WrongStatusAndAnEmptyBodyThatShouldHaveContent_ReportsBoth()
    {
        // When
        var failures = ResponseVerifier.Verify(204, 200, JValue.CreateNull(), Alice, null, null);

        // Then
        failures.Should().HaveCount(2);
        failures[0].Should().StartWith("Status code: expected 200 (OK)");
        failures[1].Should().Contain("Response body mismatch:");
    }
}
