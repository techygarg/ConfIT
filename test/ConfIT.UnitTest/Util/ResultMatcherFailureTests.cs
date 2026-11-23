namespace ConfIT.UnitTest.Util;

/// <summary>What <see cref="ResultMatcher.MatchResponseBody" /> reports when more than one thing is wrong.</summary>
public class ResultMatcherFailureTests
{
    private static Matcher Semantic(params (string Field, string Spec)[] specs) =>
        new() { Semantic = specs.ToDictionary(spec => spec.Field, spec => spec.Spec) };

    #region Every failure is reported

    [Fact]
    public void MatchResponseBody_TwoSemanticMatchersFail_ReportsBoth()
    {
        // Given
        var actual  = JToken.Parse("{'id': 'not-a-uuid', 'email': 'nope'}");
        var matcher = Semantic(("id", "isUuid"), ("email", "isEmail"));

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{}"), matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Failures.Should().HaveCount(2);
        result.Failures[0].Should().Contain("field 'id' [isUuid]").And.Contain("not-a-uuid");
        result.Failures[1].Should().Contain("field 'email' [isEmail]").And.Contain("nope");
    }

    [Fact]
    public void MatchResponseBody_SemanticPatternAndDiffAllFail_ReportsEachOnceInOrder()
    {
        // Given
        var actual   = JToken.Parse("{'id': 'not-a-uuid', 'ref': 'oops', 'name': 'bob'}");
        var expected = JToken.Parse("{'name': 'alice'}");
        var matcher  = Semantic(("id", "isUuid"));
        matcher.Pattern = new Dictionary<string, string> { ["ref"] = @"^A-\d+$" };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Failures.Should().HaveCount(3);
        result.Failures[0].Should().Contain("field 'id' [isUuid]");
        result.Failures[1].Should().Contain("field 'ref' [pattern");
        result.Failures[2].Should().Contain("name").And.Contain("alice").And.Contain("bob")
            .And.NotContain("not-a-uuid").And.NotContain("oops");
    }

    [Fact]
    public void MatchResponseBody_AbsentSemanticFieldAndAFailingOne_ReportsBoth()
    {
        // Given
        var actual  = JToken.Parse("{'email': 'nope'}");
        var matcher = Semantic(("id", "isUuid"), ("email", "isEmail"));

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{}"), matcher);

        // Then
        result.Failures.Should().HaveCount(2);
        result.Failures[0].Should().Contain("field 'id' was absent from the response");
        result.Failures[1].Should().Contain("field 'email' [isEmail]");
    }

    [Fact]
    public void MatchResponseBody_AbsentSemanticFieldThatTheExpectedBodyAlsoHas_IsReportedOnce()
    {
        // Given
        var actual   = JToken.Parse("{'name': 'alice'}");
        var expected = JToken.Parse("{'id': 'x', 'name': 'alice'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, Semantic(("id", "isUuid")));

        // Then
        result.Failures.Should().ContainSingle().Which.Should().Contain("field 'id' was absent from the response");
    }

    #endregion

    #region Pattern failures

    [Fact]
    public void MatchResponseBody_PatternDoesNotMatch_ReportsPathPatternAndValueAndNothingElse()
    {
        // Given
        var actual  = JToken.Parse("{'ref': 'oops', 'name': 'alice'}");
        var matcher = new Matcher { Pattern = new Dictionary<string, string> { ["ref"] = @"^A-\d+$" } };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{'name': 'alice'}"), matcher);

        // Then
        result.Failures.Should().Equal(@"field 'ref' [pattern ^A-\d+$]: value 'oops' does not match");
    }

    [Fact]
    public void MatchResponseBody_PatternFailsOnNestedAndArrayFields_NamesTheFullPathOfEach()
    {
        // Given
        var actual = JToken.Parse(
            "{'address': {'city': 'x1'}, 'errors': [{'path': '/ok'}, {'path': 'bad'}]}");
        var matcher = new Matcher
        {
            Pattern = new Dictionary<string, string>
            {
                ["address__city"] = "^[a-z]+$",
                ["errors__*__path"] = "^/"
            }
        };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{'errors': [{}, {}], 'address': {}}"), matcher);

        // Then
        result.Failures.Should().HaveCount(2);
        result.Failures[0].Should().Be("field 'address.city' [pattern ^[a-z]+$]: value 'x1' does not match");
        result.Failures[1].Should().Be("field 'errors[1].path' [pattern ^/]: value 'bad' does not match");
    }

    [Fact]
    public void MatchResponseBody_PatternOverNonStringValue_ShowsItCompactly()
    {
        // Given
        var actual  = JToken.Parse("{'tags': {'a': 1}}");
        var matcher = new Matcher { Pattern = new Dictionary<string, string> { ["tags"] = "^x$" } };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{}"), matcher);

        // Then
        result.Failures.Should().Equal("field 'tags' [pattern ^x$]: value '{\"a\":1}' does not match");
    }

    [Fact]
    public void MatchResponseBody_PatternAddressesNothing_Passes()
    {
        // Given
        var matcher = new Matcher
        {
            Pattern = new Dictionary<string, string> { ["ref"] = "^A", ["errors__*__path"] = "^/" }
        };

        // When
        var result = ResultMatcher.MatchResponseBody(
            JToken.Parse("{'errors': []}"), JToken.Parse("{'errors': []}"), matcher);

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    #endregion

    #region Long text

    [Fact]
    public void MatchResponseBody_LongDifferingStrings_ShowsBothFullValues()
    {
        // Given
        var actualText   = "The quick brown fox jumps over the lazy dog, and then keeps running far away";
        var expectedText = "The quick brown cat jumps over the lazy dog, and then keeps running far away";
        var actual       = new JObject { ["note"] = actualText };
        var expected     = new JObject { ["note"] = expectedText };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, new Matcher());

        // Then
        result.Failures.Should().ContainSingle().Which.Should()
            .Contain(actualText).And.Contain(expectedText).And.NotContain("@@");
    }

    [Fact]
    public void MatchResponseBody_ShortDifferingStrings_ShowsBothValues()
    {
        // When
        var result = ResultMatcher.MatchResponseBody(
            new JObject { ["note"] = "fox" }, new JObject { ["note"] = "cat" }, new Matcher());

        // Then
        result.Description.Should().Contain("fox").And.Contain("cat");
    }

    #endregion

    #region Inputs are left alone

    [Fact]
    public void MatchResponseBody_ExpectedBodyWithIgnorePatternAndSemantic_IsEqualAfterwardsToBefore()
    {
        // Given
        var actual   = JToken.Parse("{'id': 'a', 'ref': 'A-1', 'createdAt': 'now', 'name': 'alice'}");
        var expected = JToken.Parse("{'id': 'a', 'ref': 'A-1', 'createdAt': 'then', 'name': 'alice'}");
        var matcher  = new Matcher
        {
            Semantic = new Dictionary<string, string> { ["id"] = "isNotNull" },
            Pattern  = new Dictionary<string, string> { ["ref"] = "^A-" },
            Ignore   = ["createdAt"]
        };
        var actualBefore   = actual.DeepClone();
        var expectedBefore = expected.DeepClone();

        // When
        ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        JToken.DeepEquals(actual, actualBefore).Should().BeTrue();
        JToken.DeepEquals(expected, expectedBefore).Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_SameInputsTwiceWithAFailure_GiveTheSameResult()
    {
        // Given
        var actual   = JToken.Parse("{'id': 'not-a-uuid', 'ref': 'oops', 'name': 'bob'}");
        var expected = JToken.Parse("{'name': 'alice'}");
        var matcher  = Semantic(("id", "isUuid"));
        matcher.Pattern = new Dictionary<string, string> { ["ref"] = "^A-" };

        // When
        var first  = ResultMatcher.MatchResponseBody(actual, expected, matcher);
        var second = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        second.Failures.Should().Equal(first.Failures);
        first.Failures.Should().HaveCount(3);
    }

    #endregion
}
