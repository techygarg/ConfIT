namespace ConfIT.UnitTest.Matching;

public class MatchResultTests
{
    [Fact]
    public void Failures_FailedResultBuiltFromADescription_HoldsThatDescription()
    {
        // When
        var result = new MatchResult(false, "field 'id' is wrong");

        // Then
        result.Failures.Should().Equal("field 'id' is wrong");
    }

    [Fact]
    public void Failures_PassedResult_IsEmpty()
    {
        // Then
        MatchResult.Ok.Failures.Should().BeEmpty();
        new MatchResult(true, null).Failures.Should().BeEmpty();
    }

    [Fact]
    public void Failed_SeveralFailures_JoinsThemIntoTheDescriptionAndKeepsThemSeparate()
    {
        // When
        var result = MatchResult.Failed(["one", "two"]);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Be("one\n\ntwo");
        result.Failures.Should().Equal("one", "two");
    }

    [Fact]
    public void Equals_SameVerdictAndDescription_IsTrueWhateverTheFailureInstances()
    {
        // When
        var first  = MatchResult.Failed(["one", "two"]);
        var second = MatchResult.Failed(["one", "two"]);

        // Then
        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
        new MatchResult(false, "x").Should().NotBe(new MatchResult(true, "x"));
    }
}
