namespace ConfIT.UnitTest.Matching;

public class SemanticMatcherTests
{
    private static string? Apply(JToken actual, JToken? expected, string field, string spec,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? custom = null)
        => Apply(actual, expected, new Dictionary<string, string> { [field] = spec }, custom);

    // The first failure's text, or null when every matcher held; a field the response lacks throws.
    private static string? Apply(JToken actual, JToken? expected, Dictionary<string, string> semantic,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? custom)
    {
        var failures = SemanticMatcher.Evaluate(actual, expected, semantic, custom);
        if (failures.Count == 0) return null;

        return failures[0].FieldAbsent
            ? throw new InvalidOperationException(failures[0].Message)
            : failures[0].Message;
    }

    #region Format matchers

    [Theory]
    [InlineData("a1b2c3d4-e5f6-7890-abcd-ef1234567890")]
    [InlineData("A1B2C3D4-E5F6-7890-ABCD-EF1234567890")]
    public void Apply_IsUuidWithValidUuid_Passes(string uuid)
    {
        var result = Apply(JToken.Parse($"{{'id': '{uuid}'}}"), JToken.Parse("{}"), "id", "isUuid");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsUuidWithInvalidValue_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'id': 'not-a-uuid'}"), JToken.Parse("{}"), "id", "isUuid");
        result.Should().NotBeNull().And.Contain("id").And.Contain("isUuid");
    }

    [Fact]
    public void Apply_IsIsoDateWithValidDate_Passes()
    {
        var result = Apply(JToken.Parse("{'date': '2026-05-31'}"), JToken.Parse("{}"), "date", "isIsoDate");
        result.Should().BeNull();
    }

    [Theory]
    [InlineData("2026-05-31T00:00:00")]
    [InlineData("2026-05-31T00:00:00Z")]
    [InlineData("2026-05-31T00:00:00.000+05:30")]
    public void Apply_IsIsoDateWithMidnightDateTime_Passes(string midnight)
    {
        // A .NET service writes a date-only DateTime this way; isIsoDate accepted it when dates were Date tokens
        var result = Apply(JsonText.Parse($"{{'date': '{midnight}'}}"), JsonText.Parse("{}"), "date", "isIsoDate");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsIsoDateWithDateTime_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'date': '2026-05-31T10:30:00Z'}"), JToken.Parse("{}"), "date", "isIsoDate");
        result.Should().NotBeNull().And.Contain("date").And.Contain("isIsoDate");
    }

    [Theory]
    [InlineData("2026-05-31T10:30:00Z")]
    [InlineData("2026-05-31T10:30:00+05:30")]
    [InlineData("2026-05-31T10:30:00.123Z")]
    public void Apply_IsIsoDateTimeWithValidDateTime_Passes(string dateTime)
    {
        var result = Apply(JToken.Parse($"{{'createdAt': '{dateTime}'}}"), JToken.Parse("{}"), "createdAt", "isIsoDateTime");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsIsoDateTimeWithDateOnly_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'createdAt': '2026-05-31'}"), JToken.Parse("{}"), "createdAt", "isIsoDateTime");
        result.Should().NotBeNull().And.Contain("createdAt").And.Contain("isIsoDateTime");
    }

    [Fact]
    public void Apply_IsEmailWithValidEmail_Passes()
    {
        var result = Apply(JToken.Parse("{'email': 'user@example.com'}"), JToken.Parse("{}"), "email", "isEmail");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsEmailWithInvalidValue_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'email': 'not-an-email'}"), JToken.Parse("{}"), "email", "isEmail");
        result.Should().NotBeNull().And.Contain("email").And.Contain("isEmail");
    }

    [Theory]
    [InlineData("id",        "isUuid",       "a1b2c3d4-e5f6-7890-abcd-ef1234567890")]
    [InlineData("email",     "isEmail",      "user@example.com")]
    [InlineData("createdAt", "isIsoDateTime", "2026-05-31T10:30:00Z")]
    public void Apply_FormatMatcherWithTrailingNewline_ReturnsFailure(string field, string matcher, string valid)
    {
        // Given — a valid value followed by a line break: `$` alone would accept it, `\z` does not
        var actual = new JObject { [field] = valid + "\n" };

        // When
        var result = Apply(actual, new JObject(), field, matcher);

        // Then
        result.Should().NotBeNull().And.Contain(field).And.Contain(matcher);
    }

    #endregion

    #region Null matchers

    [Fact]
    public void Apply_IsNullWithNullValue_Passes()
    {
        var result = Apply(JToken.Parse("{'deletedAt': null}"), JToken.Parse("{}"), "deletedAt", "isNull");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsNullWithNonNullValue_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'deletedAt': '2026-05-31'}"), JToken.Parse("{}"), "deletedAt", "isNull");
        result.Should().NotBeNull().And.Contain("deletedAt").And.Contain("isNull");
    }

    [Fact]
    public void Apply_IsNotNullWithPresentValue_Passes()
    {
        var result = Apply(JToken.Parse("{'id': 1}"), JToken.Parse("{}"), "id", "isNotNull");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsNotNullWithNullValue_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'id': null}"), JToken.Parse("{}"), "id", "isNotNull");
        result.Should().NotBeNull().And.Contain("id").And.Contain("isNotNull");
    }

    #endregion

    #region Emptiness matchers

    [Fact]
    public void Apply_IsEmptyWithEmptyString_Passes()
    {
        var result = Apply(JToken.Parse("{'name': ''}"), JToken.Parse("{}"), "name", "isEmpty");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsEmptyWithEmptyArray_Passes()
    {
        var result = Apply(JToken.Parse("{'items': []}"), JToken.Parse("{}"), "items", "isEmpty");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsEmptyWithEmptyObject_Passes()
    {
        var result = Apply(JToken.Parse("{'meta': {}}"), JToken.Parse("{}"), "meta", "isEmpty");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsNotEmptyWithNonEmptyArray_Passes()
    {
        var result = Apply(JToken.Parse("{'items': [1, 2]}"), JToken.Parse("{}"), "items", "isNotEmpty");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_IsNotEmptyWithEmptyString_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'name': ''}"), JToken.Parse("{}"), "name", "isNotEmpty");
        result.Should().NotBeNull().And.Contain("name").And.Contain("isNotEmpty");
    }

    [Fact]
    public void Apply_IsNotEmptyWithEmptyArray_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'items': []}"), JToken.Parse("{}"), "items", "isNotEmpty");
        result.Should().NotBeNull().And.Contain("items").And.Contain("isNotEmpty");
    }

    #endregion

    #region Numeric matchers

    [Fact]
    public void Apply_GreaterThanWithValueAboveThreshold_Passes()
    {
        var result = Apply(JToken.Parse("{'count': 5}"), JToken.Parse("{}"), "count", "greaterThan(0)");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_GreaterThanWithValueAtThreshold_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'count': 0}"), JToken.Parse("{}"), "count", "greaterThan(0)");
        result.Should().NotBeNull().And.Contain("count").And.Contain("greaterThan(0)");
    }

    [Fact]
    public void Apply_GreaterThanWithNonNumericValue_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'score': 'high'}"), JToken.Parse("{}"), "score", "greaterThan(0)");
        result.Should().NotBeNull().And.Contain("score");
    }

    [Fact]
    public void Apply_LessThanWithValueBelowThreshold_Passes()
    {
        var result = Apply(JToken.Parse("{'age': 17}"), JToken.Parse("{}"), "age", "lessThan(18)");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_LessThanWithValueAtThreshold_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'age': 18}"), JToken.Parse("{}"), "age", "lessThan(18)");
        result.Should().NotBeNull().And.Contain("age").And.Contain("lessThan(18)");
    }

    #endregion

    #region Size matchers

    [Fact]
    public void Apply_HasLengthWithExactMatch_Passes()
    {
        var result = Apply(JToken.Parse("{'zip': '12345'}"), JToken.Parse("{}"), "zip", "hasLength(5)");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_HasLengthWithinInclusiveRange_Passes()
    {
        var result = Apply(JToken.Parse("{'name': 'Al'}"), JToken.Parse("{}"), "name", "hasLength(1,50)");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_HasLengthOnArray_Passes()
    {
        var result = Apply(JToken.Parse("{'tags': ['a', 'b', 'c']}"), JToken.Parse("{}"), "tags", "hasLength(3)");
        result.Should().BeNull();
    }

    [Fact]
    public void Apply_HasLengthWithMismatch_ReturnsFailure()
    {
        var result = Apply(JToken.Parse("{'zip': '1234'}"), JToken.Parse("{}"), "zip", "hasLength(5)");
        result.Should().NotBeNull().And.Contain("zip").And.Contain("hasLength(5)");
    }

    #endregion

    #region Nested fields

    [Fact]
    public void Apply_NestedFieldPath_PassesForValidValue()
    {
        var actual   = JToken.Parse("{'user': {'profile': {'id': 'a1b2c3d4-e5f6-7890-abcd-ef1234567890'}}}");
        var expected = JToken.Parse("{'user': {'profile': {}}}");

        var result = Apply(actual, expected, "user__profile__id", "isUuid");
        result.Should().BeNull();
    }

    #endregion

    #region Error cases

    [Fact]
    public void ValidateSpecs_UnknownMatcherName_ThrowsArgumentException()
    {
        var action = () => SemanticMatcher.ValidateSpecs(
            new Dictionary<string, string> { ["id"] = "isWeird" }, null);
        action.Should().Throw<ArgumentException>().WithMessage("*isWeird*id*");
    }

    [Fact]
    public void ValidateSpecs_NullSpecs_DoesNotThrow()
    {
        var action = () => SemanticMatcher.ValidateSpecs(null, null);
        action.Should().NotThrow();
    }

    [Fact]
    public void Apply_FieldAbsentFromResponse_ThrowsInvalidOperationException()
    {
        var action = () => Apply(JToken.Parse("{'name': 'test'}"), JToken.Parse("{}"), "id", "isUuid");
        action.Should().Throw<InvalidOperationException>().WithMessage("*id*absent*");
    }

    [Fact]
    public void Apply_NullExpected_DoesNotThrow()
    {
        // When response.body is omitted in the test definition but semantic matchers are declared,
        // expected is null. Actual-field validation still runs; removal from expected is skipped.
        var result = Apply(
            JToken.Parse("{'id': 'a1b2c3d4-e5f6-7890-abcd-ef1234567890'}"),
            null,
            new Dictionary<string, string> { ["id"] = "isUuid" },
            null);
        result.Should().BeNull();
    }

    #endregion

    #region Evaluate

    [Fact]
    public void Evaluate_SeveralSpecsFail_ReturnsEveryFailureInDefinitionOrder()
    {
        // Given
        var actual = JToken.Parse("{'id': 'nope', 'email': 'nope', 'age': 3}");
        var specs  = new Dictionary<string, string> { ["id"] = "isUuid", ["email"] = "isEmail", ["age"] = "greaterThan(1)" };

        // When
        var failures = SemanticMatcher.Evaluate(actual, null, specs, null);

        // Then
        failures.Select(f => f.Message).Should().SatisfyRespectively(
            first => first.Should().StartWith("field 'id' [isUuid]"),
            second => second.Should().StartWith("field 'email' [isEmail]"));
        failures.Should().OnlyContain(f => !f.FieldAbsent);
    }

    [Fact]
    public void Evaluate_AbsentField_ReturnsAFlaggedFailureAndGoesOnToTheNextSpec()
    {
        // Given
        var actual = JToken.Parse("{'email': 'nope'}");
        var specs  = new Dictionary<string, string> { ["id"] = "isUuid", ["email"] = "isEmail" };

        // When
        var failures = SemanticMatcher.Evaluate(actual, null, specs, null);

        // Then
        failures.Should().HaveCount(2);
        failures[0].Should().Be(new SemanticMatcher.SemanticFailure(
            "Semantic matcher 'isUuid': field 'id' was absent from the response", true));
        failures[1].FieldAbsent.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_FailingAndPassingFields_RemovesEveryEvaluatedFieldFromBothTokens()
    {
        // Given
        var actual   = JToken.Parse("{'id': 'nope', 'age': 30, 'name': 'alice'}");
        var expected = JToken.Parse("{'id': 'x', 'age': 30, 'name': 'alice'}");
        var specs    = new Dictionary<string, string> { ["id"] = "isUuid", ["age"] = "greaterThan(1)" };

        // When
        SemanticMatcher.Evaluate(actual, expected, specs, null);

        // Then
        var remaining = JToken.Parse("{'name': 'alice'}");
        JToken.DeepEquals(actual, remaining).Should().BeTrue();
        JToken.DeepEquals(expected, remaining).Should().BeTrue();
    }

    [Fact]
    public void Evaluate_UnknownMatcherName_ThrowsNamingTheMatcherAndTheField()
    {
        // When
        var act = () => SemanticMatcher.Evaluate(
            JToken.Parse("{'id': 1}"), null, new Dictionary<string, string> { ["id"] = "isWeird" }, null);

        // Then
        act.Should().Throw<ArgumentException>().WithMessage("*isWeird*id*");
    }

    #endregion

    #region Matchers shared with the assertion operators

    private static string? Check(string spec, string value) =>
        SemanticMatcher.CheckValue(JToken.Parse(value), spec, "field", null);

    [Fact]
    public void Contains_TextWithTheSubstring_Passes() => Check("contains(lic)", "'Alice'").Should().BeNull();

    [Fact]
    public void Contains_TextWithoutTheSubstring_Fails() => Check("contains(zzz)", "'Alice'").Should().NotBeNullOrEmpty();

    [Fact]
    public void Contains_ArrayWithTheElement_Passes() => Check("contains(admin)", "['user','admin']").Should().BeNull();

    [Fact]
    public void Contains_ArrayWithTheNumberAsAnElement_Passes() => Check("contains(5)", "[3, 5]").Should().BeNull();

    [Fact]
    public void Contains_ArrayWithTheBooleanAsAnElement_Passes() => Check("contains(true)", "[false, true]").Should().BeNull();

    [Fact]
    public void Contains_ArrayWithoutTheNumber_FailsNamingIt() =>
        Check("contains(5)", "[3, 4]").Should().Contain("5").And.Contain("[3,4]");

    [Fact]
    public void Contains_NoParameter_SaysItNeedsOne() =>
        Check("contains", "'x'").Should().Contain("requires a parameter");

    [Fact]
    public void StartsWith_MatchingPrefix_Passes() => Check("startsWith(Al)", "'Alpha'").Should().BeNull();

    [Fact]
    public void StartsWith_OtherPrefix_Fails() => Check("startsWith(Al)", "'Bravo'").Should().NotBeNullOrEmpty();

    [Theory]
    [InlineData("'done'", true)]
    [InlineData("'failed'", true)]
    [InlineData("'pending'", false)]
    [InlineData("5", false)]
    public void OneOf_ListedAndUnlistedValues_ComparesTheValuesText(string value, bool passes) =>
        (Check("oneOf(done,failed)", value) is null).Should().Be(passes);

    [Fact]
    public void OneOf_NumberListedAsText_Passes() => Check("oneOf(1, 2, 3)", "2").Should().BeNull();

    [Fact]
    public void OneOf_BooleanValue_ComparesItsLowerCaseText() => Check("oneOf(true)", "true").Should().BeNull();

    [Theory]
    [InlineData("'https://example.com/a'", true)]
    [InlineData("'http://localhost:5170/x?y=1'", true)]
    [InlineData("'not a url'", false)]
    [InlineData("'ftp://example.com/'", false)]
    [InlineData("'/relative/path'", false)]
    [InlineData("5", false)]
    public void IsUrl_AbsoluteRelativeAndNonHttpUrls_AcceptsAbsoluteHttpAndHttpsOnly(string value, bool passes) =>
        (Check("isUrl", value) is null).Should().Be(passes);

    [Fact]
    public void IsBoolean_RealBoolean_Passes() => Check("isBoolean", "false").Should().BeNull();

    [Fact]
    public void IsBoolean_TheText_true_Fails() => Check("isBoolean", "'true'").Should().Contain("expected a boolean");

    [Fact]
    public void ValidateSpecs_CustomMatcherNamedLikeANewBuiltIn_ThrowsTheConflictError()
    {
        // When
        var act = () => SemanticMatcher.ValidateSpecs(
            new Dictionary<string, string> { ["name"] = "contains(x)" },
            new Dictionary<string, SemanticMatcherFunc> { ["contains"] = (_, _) => null });

        // Then
        act.Should().Throw<ArgumentException>().WithMessage("*contains*conflicts with a built-in matcher name*");
    }

    #endregion

    #region CheckValue

    [Fact]
    public void CheckValue_ValueSatisfiesTheMatcher_ReturnsNull() =>
        SemanticMatcher.CheckValue(new JValue("alice@example.com"), "isEmail", "X-Owner", null).Should().BeNull();

    [Fact]
    public void CheckValue_ValueBreaksTheMatcher_ReturnsTheReason() =>
        SemanticMatcher.CheckValue(new JValue("nope"), "isEmail", "X-Owner", null).Should().NotBeNullOrEmpty();

    [Fact]
    public void CheckValue_ParameterisedMatcher_PassesTheParameter() =>
        SemanticMatcher.CheckValue(new JValue("abc"), "hasLength(3)", "X-Code", null).Should().BeNull();

    [Fact]
    public void CheckValue_UnknownMatcher_ThrowsNamingTheMatcherAndTheField()
    {
        // When
        var act = () => SemanticMatcher.CheckValue(new JValue("x"), "isWeird", "X-Code", null);

        // Then
        act.Should().Throw<ArgumentException>().WithMessage("*isWeird*X-Code*");
    }

    #endregion

    #region Custom matcher extension

    [Fact]
    public void Apply_CustomMatcherName_DelegatesToCustomFunc()
    {
        var custom = new Dictionary<string, SemanticMatcherFunc>
        {
            ["isDomainId"] = (token, _) =>
                token.Value<string>()?.StartsWith("DOM-") == true ? null : "Expected DOM-{n} format"
        };

        var result = Apply(JToken.Parse("{'code': 'DOM-42'}"), JToken.Parse("{}"), "code", "isDomainId", custom);
        result.Should().BeNull();
    }

    #endregion

    [Theory]
    [InlineData("isIsoDateTime", "'Sun, 31 May 2026 10:00:00 GMT'")]
    [InlineData("isIsoDateTime", "'2026-05-31 10:00:00 UTC'")]
    [InlineData("isIsoDate", "'Sun, 31 May 2026 00:00:00 GMT'")]
    public void Check_DateTextThatIsNotIso_Fails(string spec, string value) =>
        Check(spec, value).Should().NotBeNullOrEmpty();

    [Theory]
    [InlineData("isIsoDateTime", "'2026-05-31T10:00:00Z'")]
    [InlineData("isIsoDateTime", "'2026-05-31T10:00:00.1234567+05:30'")]
    [InlineData("isIsoDateTime", "'2026-05-31T10:00'")]
    [InlineData("isIsoDate", "'2026-05-31'")]
    [InlineData("isIsoDate", "'2026-05-31T00:00:00'")]
    public void Check_IsoDateText_Passes(string spec, string value) =>
        Check(spec, value).Should().BeNull();

    [Fact]
    public void Check_GreaterThanOnAHugeFloat_IsAResultNotAnException() =>
        Check("greaterThan(1)", "1e300").Should().BeNull();

    [Fact]
    public void Check_GreaterThanOnAnIntegerBeyondLong_IsAResultNotAnException() =>
        Check("greaterThan(0)", "18446744073709551615").Should().BeNull();

    [Theory]
    [InlineData("'2026-05-31t10:00:00z'")]
    [InlineData("'2026-05-31T10:00:00+0530'")]
    public void Check_IsoDateTimeInRfc3339Variants_Passes(string value) =>
        Check("isIsoDateTime", value).Should().BeNull();
}
