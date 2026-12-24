namespace ConfIT.UnitTest.Matching;

/// <summary>The branches of pairing that the matcher tests do not reach.</summary>
public class ArrayPairingTests
{
    private static readonly MatchSettings AnyOrder = new(false, true);

    [Fact]
    public void Matches_ArraysUnderOrderedSettings_ComparesPositionByPosition()
    {
        // Given
        var settings = new MatchSettings(false, false);

        // When / Then
        ArrayPairing.Matches(JToken.Parse("[1,2]"), JToken.Parse("[1,2]"), settings).Should().BeTrue();
        ArrayPairing.Matches(JToken.Parse("[2,1]"), JToken.Parse("[1,2]"), settings).Should().BeFalse();
        ArrayPairing.Matches(JToken.Parse("[1]"), JToken.Parse("[1,2]"), settings).Should().BeFalse();
    }

    [Fact]
    public void Pair_NestedArraysThatSharePositions_PairsTheMostAlikeLeftover()
    {
        // Given
        var actual   = new List<JToken> { JToken.Parse("[1,2]"), JToken.Parse("[7,8]") };
        var expected = new List<JToken> { JToken.Parse("[1,3]") };

        // When
        var partnerOf = ArrayPairing.Pair(actual, expected, AnyOrder);

        // Then
        partnerOf.Should().Equal(0);
    }

    [Fact]
    public void Pair_ScalarAgainstObject_SharesNothingSoTheyStayUnpaired()
    {
        // Given
        var actual   = new List<JToken> { JToken.Parse("1") };
        var expected = new List<JToken> { JToken.Parse("""{"a":1}""") };

        // When
        var partnerOf = ArrayPairing.Pair(actual, expected, AnyOrder);

        // Then
        partnerOf.Should().Equal(-1);
    }
}
