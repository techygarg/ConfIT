namespace ConfIT.UnitTest.Matching;

public class ResultMatcherTests
{
    #region Basic matching

    [Fact]
    public void MatchResponseBody_IdenticalJson_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'name': 'test', 'value': 123}");
        var expected = JToken.Parse("{'name': 'test', 'value': 123}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, new Matcher());

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_PatternMatchesFieldValue_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'id': 'abc-123', 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");
        var matcher  = new Matcher { Pattern = new Dictionary<string, string> { ["id"] = "[a-z]+-\\d+" } };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_IgnoreFields_ExcludesFromComparison()
    {
        // Given
        var actual   = JToken.Parse("{'id': '123', 'name': 'test', 'timestamp': '2023-01-01'}");
        var expected = JToken.Parse("{'name': 'test'}");
        var matcher  = new Matcher { Ignore = ["id", "timestamp"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_PathScopedIgnore_OnlyRemovesMatchingField()
    {
        // Given
        var actual   = JToken.Parse("{'data': {'id': '123'}, 'metadata': {'id': '456'}}");
        var expected = JToken.Parse("{'data': {}, 'metadata': {'id': '456'}}");
        var matcher  = new Matcher { Ignore = ["data__id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_PathScopedIgnoreAndASameNamedFieldElsewhereDiffers_FailsOnTheOtherField()
    {
        // Given — `id` differs under both parents but only data__id is ignored. A rule that ignored every
        // field called `id` would hide the metadata difference too, which the equal-valued case above can't show.
        var actual   = JToken.Parse("{'data': {'id': '123'}, 'metadata': {'id': '456'}}");
        var expected = JToken.Parse("{'data': {'id': '000'}, 'metadata': {'id': '999'}}");
        var matcher  = new Matcher { Ignore = ["data__id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("metadata")
            .And.Contain("\"999\"")
            .And.Contain("\"456\"")
            .And.NotContain("\"123\"")
            .And.NotContain("\"000\"");
    }

    [Fact]
    public void MatchResponseBody_DeepNestedIgnore_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'level1': {'level2': {'level3': {'id': '123'}}}}");
        var expected = JToken.Parse("{'level1': {'level2': {'level3': {}}}}");
        var matcher  = new Matcher { Ignore = ["level1__level2__level3__id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_NullMatcher_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'id': '123', 'name': 'test'}");
        var expected = JToken.Parse("{'id': '123', 'name': 'test'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, null);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_EmptyPatternDictionary_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'id': '123', 'name': 'test'}");
        var expected = JToken.Parse("{'id': '123', 'name': 'test'}");
        var matcher  = new Matcher { Pattern = new Dictionary<string, string>() };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_EmptyIgnoreList_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'id': '123', 'name': 'test'}");
        var expected = JToken.Parse("{'id': '123', 'name': 'test'}");
        var matcher  = new Matcher { Ignore = [] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    #endregion

    #region Error cases

    [Fact]
    public void MatchResponseBody_NullActual_ThrowsException()
    {
        // Given
        JToken actual   = null;
        var expected    = JToken.Parse("{}");

        // When / Then — null actual is a caller error; DeepClone throws
        var action = () => ResultMatcher.MatchResponseBody(actual, expected, new Matcher());
        action.Should().Throw<Exception>();
    }

    [Fact]
    public void MatchResponseBody_NullExpected_ReturnsFailed()
    {
        // Given
        var actual      = JToken.Parse("{}");
        JToken expected = null;

        // When — null expected means "expect nothing"; diff against actual returns failure
        var result = ResultMatcher.MatchResponseBody(actual, expected, new Matcher());

        // Then
        result.Passed.Should().BeFalse();
    }

    [Fact]
    public void MatchResponseBody_NullExpectedWithSemanticMatcher_DoesNotThrow()
    {
        // Given — response.body omitted in test definition but semantic matcher declared
        var actual  = JToken.Parse("{'id': 'a1b2c3d4-e5f6-7890-abcd-ef1234567890'}");
        var matcher = new Matcher { Semantic = new Dictionary<string, string> { ["id"] = "isUuid" } };

        // When / Then — must not throw NullReferenceException
        var act = () => ResultMatcher.MatchResponseBody(actual, null, matcher);
        act.Should().NotThrow();
    }

    [Fact]
    public void MatchResponseBody_InvalidRegexPattern_ThrowsArgumentException()
    {
        // Given
        var actual   = JToken.Parse("{'id': '123', 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");
        var matcher  = new Matcher { Pattern = new Dictionary<string, string> { ["id"] = "[" } };

        // When / Then
        var action = () => ResultMatcher.MatchResponseBody(actual, expected, matcher);
        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MatchResponseBody_ExpectedFieldMissingFromActual_ReturnsFailed()
    {
        // Given
        var actual   = JToken.Parse("{'name': 'John', 'age': 30}");
        var expected = JToken.Parse("{'name': 'John', 'age': 30, 'extra': 'field'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, new Matcher());

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().NotBeNullOrWhiteSpace();
    }

    #endregion

    #region Failure output

    [Fact]
    public void MatchResponseBody_FieldsDiffer_DescriptionNamesField()
    {
        // Given
        var actual   = JToken.Parse("{'name': 'alice'}");
        var expected = JToken.Parse("{'name': 'bob'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("name")
            .And.Contain("expected:")
            .And.Contain("\"bob\"")
            .And.Contain("actual:")
            .And.Contain("\"alice\"");
    }

    [Fact]
    public void MatchResponseBody_MultipleFieldsDiffer_DescriptionIncludesAllFields()
    {
        // Given
        var actual   = JToken.Parse("{'name': 'alice', 'age': 30}");
        var expected = JToken.Parse("{'name': 'bob',   'age': 31}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("name").And.Contain("age");
    }

    [Fact]
    public void MatchResponseBody_BodyDiffers_DescriptionContainsHeader()
    {
        // Given
        var actual   = JToken.Parse("{'x': 1}");
        var expected = JToken.Parse("{'x': 2}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("Response body mismatch:");
    }

    #endregion

    #region Semantic matchers

    [Fact]
    public void MatchResponseBody_SemanticMatcherValid_PassesAndRemovesField()
    {
        // Given
        var actual   = JToken.Parse("{'id': 5, 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");
        var matcher  = new Matcher { Semantic = new Dictionary<string, string> { ["id"] = "greaterThan(0)" } };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_SemanticMatcherFails_ReturnedDescriptionNamesField()
    {
        // Given
        var actual   = JToken.Parse("{'id': -1, 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");
        var matcher  = new Matcher { Semantic = new Dictionary<string, string> { ["id"] = "greaterThan(0)" } };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("id").And.Contain("greaterThan(0)");
    }

    [Fact]
    public void MatchResponseBody_CustomMatcher_PassesForValidValue()
    {
        // Given
        var actual   = JToken.Parse("{'code': 'DOM-42', 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");
        var matcher  = new Matcher { Semantic = new Dictionary<string, string> { ["code"] = "isDomainId" } };
        var custom   = new Dictionary<string, SemanticMatcherFunc>
        {
            ["isDomainId"] = (token, _) =>
                token.Value<string>()?.StartsWith("DOM-") == true ? null : "Expected DOM-{n} format"
        };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher, custom);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_AllThreeMatcherTypes_EachApplied()
    {
        // Given
        var actual = JToken.Parse(
            "{'id': 'a1b2c3d4-e5f6-7890-abcd-ef1234567890', 'code': 'ABC-123', 'createdAt': '2026-05-31', 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");
        var matcher  = new Matcher
        {
            Semantic = new Dictionary<string, string> { ["id"]   = "isUuid" },
            Pattern  = new Dictionary<string, string> { ["code"] = "[A-Z]+-\\d+" },
            Ignore   = ["createdAt"]
        };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    #endregion

    #region Assertions

    // A direct call has only the body, so it judges the body assertions itself; status and header ones need the pipeline.
    private static Matcher Asserting(string path, string op, string operand) =>
        new() { Assert = [new AssertRule { Path = path, Operators = { [op] = JToken.Parse(operand) } }] };

    [Fact]
    public void MatchResponseBody_FailingBodyAssertion_ReportsItInsteadOfDroppingTheField()
    {
        // Given
        var actual   = JToken.Parse("{'id': 0, 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, Asserting("$.body.id", "gt", "0"));

        // Then
        result.Passed.Should().BeFalse();
        result.Failures.Should().ContainSingle().Which.Should().StartWith("Assert $.body.id gt 0");
    }

    [Fact]
    public void MatchResponseBody_PassingBodyAssertion_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'id': 7, 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'test'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, Asserting("$.body.id", "gt", "0"));

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    [Fact]
    public void MatchResponseBody_StatusAssertion_IsLeftToThePipeline()
    {
        // Given
        var body = JToken.Parse("{'name': 'test'}");

        // When
        var result = ResultMatcher.MatchResponseBody(body, body.DeepClone(), Asserting("$.statusCode", "eq", "201"));

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    [Fact]
    public void MatchResponseBody_FailingAssertionAndADifferentField_ListsTheAssertionFirst()
    {
        // Given
        var actual   = JToken.Parse("{'id': 0, 'name': 'test'}");
        var expected = JToken.Parse("{'name': 'other'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, Asserting("$.body.id", "gt", "0"));

        // Then
        result.Failures.Should().HaveCount(2);
        result.Failures[0].Should().StartWith("Assert $.body.id");
    }

    [Fact]
    public void MatchResponseBody_AssertionOnTheWholeBody_IsJudged() =>
        ResultMatcher.MatchResponseBody(JToken.Parse("[1, 2]"), JToken.Parse("[1, 2]"), Asserting("$.body", "count", "3"))
            .Passed.Should().BeFalse();

    [Fact]
    public void MatchResponseBody_AssertionOnTheRawText_IsLeftToThePipeline()
    {
        // Given
        var body = JToken.Parse("{'name': 'test'}");

        // When
        var result = ResultMatcher.MatchResponseBody(body, body.DeepClone(), Asserting("$.bodyText", "eq", "'other'"));

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    [Fact]
    public void MatchResponseBody_AssertionWithAnUnknownOperator_ThrowsNamingIt()
    {
        // Given
        var body = JToken.Parse("{'id': 1}");

        // When
        var act = () => ResultMatcher.MatchResponseBody(body, body.DeepClone(), Asserting("$.body.id", "bigger", "0"));

        // Then
        act.Should().Throw<ArgumentException>().WithMessage("*'bigger'*");
    }

    #endregion

    #region Field names that are not plain identifiers

    [Theory]
    [InlineData("user profile")]
    [InlineData("user.profile")]
    public void MatchResponseBody_PatternUnderAParentWithASpaceOrDot_ChecksTheField(string parent)
    {
        // Given
        var actual   = new JObject { [parent] = new JObject { ["id"] = "abc" } };
        var expected = new JObject { [parent] = new JObject() };
        var matcher  = new Matcher { Pattern = new Dictionary<string, string> { [$"{parent}__id"] = "^\\d+$" } };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("pattern");
    }

    [Fact]
    public void MatchResponseBody_IgnoreUnderAParentWithASpace_RemovesTheField()
    {
        // Given
        var actual   = JToken.Parse("{'user profile': {'id': 'x', 'name': 'a'}}");
        var expected = JToken.Parse("{'user profile': {'name': 'a'}}");
        var matcher  = new Matcher { Ignore = ["user profile__id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    #endregion

    #region Array-wildcard matching

    [Fact]
    public void MatchResponseBody_WildcardIgnoreAcrossArrayEntries_RemovesFieldFromEachEntry()
    {
        // Given
        var actual = JToken.Parse(
            "{'errors': [" +
            "{'message': 'a', 'extensions': {'code': 'X'}}," +
            "{'message': 'b', 'extensions': {'code': 'Y'}}," +
            "{'message': 'c', 'extensions': {'code': 'Z'}}" +
            "]}");
        var expected = JToken.Parse(
            "{'errors': [{'message': 'a'}, {'message': 'b'}, {'message': 'c'}]}");
        var matcher = new Matcher { Ignore = ["errors__*__extensions"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_WildcardPatternEntryFailsRegex_DescriptionNamesConcreteIndex()
    {
        // Given
        var actual = JToken.Parse(
            "{'errors': [{'code': 'ERR-1'}, {'code': 'bad-format'}, {'code': 'ERR-3'}]}");
        var expected = JToken.Parse("{'errors': [{}, {}, {}]}");
        var matcher  = new Matcher
        {
            Pattern = new Dictionary<string, string> { ["errors__*__code"] = "^ERR-\\d+$" }
        };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("errors[1]");
    }

    [Fact]
    public void MatchResponseBody_WildcardIgnoreOnEmptyArray_Passes()
    {
        // Given
        var actual   = JToken.Parse("{'errors': []}");
        var expected = JToken.Parse("{'errors': []}");
        var matcher  = new Matcher { Ignore = ["errors__*__extensions"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_WildcardIgnoreTwoLevelsDeep_RemovesNestedArrayField()
    {
        // Given
        var actual = JToken.Parse(
            "{'data': {'nested': {'items': [" +
            "{'value': 1, 'keep': 'a'}," +
            "{'value': 2, 'keep': 'b'}" +
            "]}}}");
        var expected = JToken.Parse(
            "{'data': {'nested': {'items': [{'keep': 'a'}, {'keep': 'b'}]}}}");
        var matcher = new Matcher { Ignore = ["data__nested__items__*__value"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_NonWildcardIgnoreWithArraySibling_OnlyRemovesExactPathMatch()
    {
        // Given — proves the normalize-and-compare rewrite behaves identically to the old
        // exact-equality check for non-wildcard rules, even when an array sits alongside the
        // ignored field (regression guard for the wildcard-matching change)
        var actual = JToken.Parse(
            "{'data': {'id': '123'}, 'errors': [{'id': 'e1'}, {'id': 'e2'}]}");
        var expected = JToken.Parse(
            "{'data': {}, 'errors': [{'id': 'e1'}, {'id': 'e2'}]}");
        var matcher = new Matcher { Ignore = ["data__id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_NonWildcardIgnoreAndAnArrayEntryFieldOfTheSameNameDiffers_FailsOnTheArrayEntry()
    {
        // Given — only data__id is ignored, so the `id` inside the array entry still counts. A rule that
        // matched on the field name alone would hide it; the equal-valued case above can't show that.
        var actual   = JToken.Parse("{'data': {'id': '123'}, 'errors': [{'id': 'e1'}]}");
        var expected = JToken.Parse("{'data': {'id': '000'}, 'errors': [{'id': 'x1'}]}");
        var matcher  = new Matcher { Ignore = ["data__id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("errors")
            .And.Contain("\"x1\"")
            .And.Contain("\"e1\"")
            .And.NotContain("\"123\"");
    }

    [Fact]
    public void MatchResponseBody_WildcardIgnoreAndAnotherArrayFieldOfTheSameNameDiffers_FailsOnTheOtherArray()
    {
        // Given — `errors__*__id` covers the entries of `errors` only; the `id` inside `other` must still be compared
        var actual   = JToken.Parse("{'errors': [{'id': 'e1'}], 'other': [{'id': 'o1'}]}");
        var expected = JToken.Parse("{'errors': [{'id': 'x1'}], 'other': [{'id': 'o2'}]}");
        var matcher  = new Matcher { Ignore = ["errors__*__id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, expected, matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("other")
            .And.Contain("\"o2\"")
            .And.Contain("\"o1\"")
            .And.NotContain("\"e1\"");
    }

    #endregion

    #region Empty and non-JSON bodies

    [Fact]
    public void MatchResponseBody_EmptyBodyAndNullExpected_Passes()
    {
        // When
        var result = ResultMatcher.MatchResponseBody(EmptyBody(), JValue.CreateNull(), null);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_EmptyBodyAndOmittedExpected_Passes()
    {
        // When
        var result = ResultMatcher.MatchResponseBody(EmptyBody(), null, null);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_EmptyBodyAndNullExpectedWithIgnoreMatcher_Passes()
    {
        // Given
        var matcher = new Matcher { Ignore = ["id"] };

        // When
        var result = ResultMatcher.MatchResponseBody(EmptyBody(), JValue.CreateNull(), matcher);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Fact]
    public void MatchResponseBody_EmptyBodyAndOmittedExpectedWithSemanticMatcher_FailsNamingTheAbsentField()
    {
        // Given — an empty body does not short-circuit the matchers, so a semantic matcher on a field that is not
        // there cannot pass silently
        var matcher = new Matcher { Semantic = new Dictionary<string, string> { ["id"] = "isUuid" } };

        // When
        var result = ResultMatcher.MatchResponseBody(EmptyBody(), null, matcher);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("field 'id' was absent from the response");
    }

    [Fact]
    public void MatchResponseBody_JsonNullLiteralAndNullExpected_Passes()
    {
        // Given — the literal null is a JSON body, not an empty one, and matched a null expectation before
        var actual = JToken.Parse("null");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JValue.CreateNull(), null);

        // Then
        result.Passed.Should().BeTrue();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("\"\"")]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("{'name': 'alice'}")]
    public void MatchResponseBody_EmptyBodyAndNonNullExpected_FailsNamingEmptyBody(string expectedJson)
    {
        // When
        var result = ResultMatcher.MatchResponseBody(EmptyBody(), JToken.Parse(expectedJson), null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("response body was empty").And.Contain("<empty body>");
    }

    [Fact]
    public void MatchResponseBody_EmptyBodyAndObjectExpected_ShowsTheExpectedBody()
    {
        // When
        var result = ResultMatcher.MatchResponseBody(EmptyBody(), JToken.Parse("{'name': 'alice'}"), null);

        // Then
        result.Description.Should().Contain("""{"name":"alice"}""");
    }

    [Fact]
    public void MatchResponseBody_JsonObjectAndNullExpected_FailsNamingExpectedEmptyBodyAndShowsActual()
    {
        // Given
        var actual = JToken.Parse("{'id': 7, 'name': 'alice'}");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JValue.CreateNull(), null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("expected an empty body").And.Contain("""{"id":7,"name":"alice"}""");
    }

    [Fact]
    public void MatchResponseBody_NotJsonBody_FailsWithContentTypeAndExcerpt()
    {
        // Given
        var actual = NotJsonBody("<html>Bad Gateway</html>", "text/html; charset=utf-8");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{'ok': true}"), null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("not JSON").And.Contain("text/html; charset=utf-8")
            .And.Contain("<html>Bad Gateway</html>").And.Contain("""{"ok":true}""");
    }

    [Fact]
    public void MatchResponseBody_NotJsonBodyEqualToJsonStringExpected_StillFails()
    {
        // Given — the raw text OK is also the JSON string "OK"; the annotation keeps it from matching
        var actual = NotJsonBody("OK");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, new JValue("OK"), null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("not JSON");
    }

    [Fact]
    public void MatchResponseBody_NotJsonBodyAndNullExpected_FailsNamingExpectedEmptyBody()
    {
        // When
        var result = ResultMatcher.MatchResponseBody(NotJsonBody("OK"), JValue.CreateNull(), null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("expected an empty body").And.Contain("OK");
    }

    [Fact]
    public void MatchResponseBody_NotJsonBodyWithoutContentType_NamesNoContentType()
    {
        // When
        var result = ResultMatcher.MatchResponseBody(NotJsonBody("OK", contentType: null), JToken.Parse("{}"), null);

        // Then
        result.Description.Should().Contain("content type: none");
    }

    [Fact]
    public void MatchResponseBody_LongNotJsonBody_ShowsTheFirst200CharactersOnly()
    {
        // Given
        var actual = NotJsonBody(new string('a', 500));

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{}"), null);

        // Then
        result.Description.Should().Contain(new string('a', 200) + "…").And.NotContain(new string('a', 201));
    }

    [Fact]
    public void MatchResponseBody_MultiLineNotJsonBody_ShowsTheExcerptOnOneLine()
    {
        // Given
        var actual = NotJsonBody("<html>\n  <body>Bad Gateway</body>\r\n</html>");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{}"), null);

        // Then
        result.Description.Should().Contain("<html> <body>Bad Gateway</body> </html>");
    }

    [Fact]
    public void MatchResponseBody_BodyKindWithoutARule_ThrowsInsteadOfComparingAsJson()
    {
        // Given — a kind added later (text, XML) must get a rule in BodyPresence, not fall into the structural diff
        var actual = Annotated(new JValue("OK"), (ResponseBodyKind)99, "text/plain", "OK");

        // When
        var act = () => ResultMatcher.MatchResponseBody(actual, new JValue("OK"), null);

        // Then
        act.Should().Throw<NotSupportedException>().WithMessage("*'99'*");
    }

    [Fact]
    public void MatchResponseBody_JsonNullLiteralAndObjectExpected_ReportsRootDiffNotEmptyBody()
    {
        // Given — the literal null is a JSON body, so it keeps the structural diff it always had
        var actual = JToken.Parse("null");

        // When
        var result = ResultMatcher.MatchResponseBody(actual, JToken.Parse("{'name': 'alice'}"), null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("(root)").And.NotContain("response body was empty");
    }

    private static JToken EmptyBody() =>
        Annotated(JValue.CreateNull(), ResponseBodyKind.Empty, "application/json", string.Empty);

    private static JToken NotJsonBody(string text, string? contentType = "text/plain") =>
        Annotated(new JValue(text), ResponseBodyKind.NotJson, contentType, text);

    private static JToken Annotated(JToken token, ResponseBodyKind kind, string? contentType, string text)
    {
        token.AddAnnotation(new ResponseBodyInfo(kind, contentType, text));
        return token;
    }

    #endregion
}
