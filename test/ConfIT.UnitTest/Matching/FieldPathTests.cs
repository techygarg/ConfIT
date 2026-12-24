namespace ConfIT.UnitTest.Matching;

/// <summary>The rules for naming a field in <c>ignore</c>, <c>pattern</c> and <c>semantic</c>, one row per rule.</summary>
public class FieldPathTests
{
    public static TheoryData<string, string, string[]> FindInRules => new()
    {
        // a bare name matches at any depth
        { """{"id":1,"a":{"id":2}}""", "id", ["id", "a.id"] },
        // parents are the names above the field, from the root down
        { """{"id":1,"a":{"id":2}}""", "a__id", ["a.id"] },
        { """{"order":{"address":{"city":"x"}}}""", "address__city", [] },
        { """{"order":{"address":{"city":"x"}}}""", "order__address__city", ["order.address.city"] },
        // an array element is named with *, and is not skipped over
        { """{"items":[{"id":1},{"id":2}]}""", "items__*__id", ["items[0].id", "items[1].id"] },
        { """{"items":[{"id":1}]}""", "items__id", [] },
        // a name with a space is found by its name, not by its bracketed path
        { """{"user profile":{"id":1}}""", "user profile__id", ["['user profile'].id"] },
        // nothing to find
        { """{"a":1}""", "missing", [] },
        { "[1,2]", "a", [] }
    };

    [Theory]
    [MemberData(nameof(FindInRules))]
    public void FindIn_PathAgainstBody_FindsTheNamedProperties(string body, string path, string[] expectedPaths)
    {
        // Given
        var token = JToken.Parse(body);

        // When
        var found = FieldPath.FindIn(token, path);

        // Then
        found.Select(property => property.Path).Should().Equal(expectedPaths);
    }

    [Theory]
    [InlineData("id", "id")]
    [InlineData("address__city", "address.city")]
    [InlineData("items__0__id", "items.0.id")]
    public void ToJsonPath_SeparatedNames_JoinsThemWithDots(string path, string expected) =>
        FieldPath.ToJsonPath(path).Should().Be(expected);

    [Theory]
    [InlineData("items__*__id", true)]
    [InlineData("*", true)]
    [InlineData("items", false)]
    [InlineData("a*__b", false)]
    public void HasWildcard_Path_IsTrueOnlyForAWholeStarSegment(string path, bool expected) =>
        FieldPath.HasWildcard(path).Should().Be(expected);
}
