namespace ConfIT.UnitTest.Util;

public class ConfITAssertionExceptionTests
{
    [Fact]
    public void Message_OneFailure_IsThatFailureAlone()
    {
        // When
        var exception = new ConfITAssertionException(["Status code: expected 201, but the response was 400"]);

        // Then
        exception.Message.Should().Be("Status code: expected 201, but the response was 400");
        exception.Failures.Should().ContainSingle();
    }

    [Fact]
    public void Message_SeveralFailures_StartsWithTheCountAndNumbersEachFailure()
    {
        // When
        var exception = new ConfITAssertionException(["first problem", "second problem", "third problem"]);

        // Then
        exception.Message.Should().Be(
            "3 verification failures:\n\n1. first problem\n\n2. second problem\n\n3. third problem");
        exception.Failures.Should().Equal("first problem", "second problem", "third problem");
    }

    [Fact]
    public void Constructor_NoFailures_ThrowsArgumentException()
    {
        // When
        Action act = () => new ConfITAssertionException([]);

        // Then
        act.Should().Throw<ArgumentException>().WithMessage("*at least one failure*");
    }

    [Fact]
    public void Failures_ListChangedAfterConstruction_IsNotAffected()
    {
        // Given
        var failures  = new List<string> { "first" };
        var exception = new ConfITAssertionException(failures);

        // When
        failures.Add("second");

        // Then
        exception.Failures.Should().Equal("first");
    }

    [Fact]
    public void Type_DerivesFromExceptionOnly_SoTheLibraryNeedsNoTestFramework()
    {
        // Then
        typeof(ConfITAssertionException).BaseType.Should().Be(typeof(Exception));
    }
}
