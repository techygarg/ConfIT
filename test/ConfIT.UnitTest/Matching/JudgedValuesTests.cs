namespace ConfIT.UnitTest.Matching;

public class JudgedValuesTests
{
    [Fact]
    public void LeaveOut_PropertyValue_RemovesTheProperty()
    {
        // Given
        var body = JObject.Parse("""{"id":1,"name":"a"}""");

        // When
        JudgedValues.LeaveOut(body["id"]);

        // Then
        body.ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"name":"a"}""");
    }

    [Fact]
    public void LeaveOut_ArrayElement_ReplacesItWithNullSoLaterIndicesHold()
    {
        // Given
        var body = JObject.Parse("""{"items":[1,2,3]}""");

        // When
        JudgedValues.LeaveOut(body.SelectToken("$.items[1]"));

        // Then
        body.ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"items":[1,null,3]}""");
    }

    [Fact]
    public void LeaveOut_ValueNotFound_ChangesNothing()
    {
        // Given
        var body = JObject.Parse("""{"id":1}""");

        // When
        JudgedValues.LeaveOut(body.SelectToken("$.missing"));

        // Then
        body.ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"id":1}""");
    }

    [Fact]
    public void LeaveOut_PathsOnBothSidesWithNoExpectedBody_TakesThemFromTheActualOnly()
    {
        // Given
        var actual   = JObject.Parse("""{"id":1,"tags":["a","b"],"name":"x"}""");
        var expected = JObject.Parse("""{"id":9,"tags":["z","b"],"name":"x"}""");

        // When
        JudgedValues.LeaveOut(actual, expected, ["$.id", "$.tags[0]"]);
        JudgedValues.LeaveOut(actual, null, ["$.name"]);

        // Then
        actual.ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"tags":[null,"b"]}""");
        expected.ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"tags":[null,"b"],"name":"x"}""");
    }
}
