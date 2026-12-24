namespace ConfIT.UnitTest.Matching;

public class AssertionOperatorsTests
{
    private static string? Check(string op, string actual, string operand) =>
        AssertionOperators.Evaluate(op, JToken.Parse(actual), JToken.Parse(operand));

    #region eq and ne

    [Theory]
    [InlineData("42", "42")]
    [InlineData("'Alice'", "'Alice'")]
    [InlineData("true", "true")]
    [InlineData("{'a': 1}", "{'a': 1}")]
    public void Eq_EqualValues_Holds(string actual, string operand) =>
        Check("eq", actual, operand).Should().BeNull();

    [Fact]
    public void Eq_NumberAgainstItsTextForm_FailsBecauseTypesDiffer() =>
        Check("eq", "42", "'42'").Should().Be("expected \"42\", actual 42");

    [Fact]
    public void Ne_DifferentValues_Holds() => Check("ne", "1", "2").Should().BeNull();

    [Fact]
    public void Ne_SameValue_Fails() => Check("ne", "'a'", "'a'").Should().Contain("other than");

    #endregion

    #region Numeric

    [Theory]
    [InlineData("gt", "5", "4", true)]
    [InlineData("gt", "5", "5", false)]
    [InlineData("gte", "5", "5", true)]
    [InlineData("lt", "4", "5", true)]
    [InlineData("lt", "5", "5", false)]
    [InlineData("lte", "5", "5", true)]
    [InlineData("gt", "5.5", "5.4", true)]
    public void Comparison_Numbers_FollowsTheOperator(string op, string actual, string operand, bool holds) =>
        (Check(op, actual, operand) is null).Should().Be(holds);

    [Fact]
    public void Gt_ValueBelowTheOperand_FailureShowsTheSymbolOperandAndActual() =>
        Check("gt", "17", "18").Should().Be("expected > 18, actual 17");

    [Fact]
    public void Gt_OnText_FailsNamingTheTypeInsteadOfThrowing() =>
        Check("gt", "'abc'", "5").Should().Be("the value is a string, not a number (actual \"abc\")");

    [Fact]
    public void Lt_OnAnArray_NamesTheType() =>
        Check("lt", "[1]", "5").Should().StartWith("the value is an array");

    #endregion

    #region Text and collections

    [Fact]
    public void StartsWith_MatchingPrefix_Holds() => Check("startsWith", "'Alice'", "'Al'").Should().BeNull();

    [Fact]
    public void StartsWith_PrefixInAnotherCase_Fails() => Check("startsWith", "'Alice'", "'al'").Should().NotBeNull();

    [Fact]
    public void StartsWith_OnANumber_FailsNamingTheType() =>
        Check("startsWith", "5", "'5'").Should().StartWith("the value is a number, not text");

    [Fact]
    public void EndsWith_MatchingSuffix_Holds() => Check("endsWith", "'Alice'", "'ice'").Should().BeNull();

    [Fact]
    public void Contains_SubstringOfText_Holds() => Check("contains", "'Alice'", "'lic'").Should().BeNull();

    [Fact]
    public void Contains_ElementOfAnArray_Holds() => Check("contains", "['user','admin']", "'admin'").Should().BeNull();

    [Fact]
    public void Contains_MissingElement_Fails() =>
        Check("contains", "['user']", "'admin'").Should().Contain("contain \"admin\"");

    [Fact]
    public void Contains_OnANumber_FailsNamingTheType() =>
        Check("contains", "5", "'5'").Should().Contain("applies to text or an array");

    [Fact]
    public void In_ValueInTheList_Holds() => Check("in", "'done'", "['done','failed']").Should().BeNull();

    [Fact]
    public void In_ValueNotInTheList_ShowsTheListAndTheValue() =>
        Check("in", "'pending'", "['done','failed']").Should().Be("expected one of [\"done\",\"failed\"], actual \"pending\"");

    [Fact]
    public void Matches_RegexOverTheValuesText_Holds() => Check("matches", "'A-123'", @"'^A-\\d+$'").Should().BeNull();

    [Fact]
    public void Matches_NoMatch_Fails() => Check("matches", "'oops'", @"'^A-\\d+$'").Should().Contain("expected a match");

    [Fact]
    public void Count_ArrayOfTheRightSize_Holds() => Check("count", "[1,2,3]", "3").Should().BeNull();

    [Fact]
    public void Count_ArrayOfAnotherSize_ShowsExpectedAndActual() =>
        Check("count", "[1,2]", "3").Should().Be("expected 3, actual 2");

    [Fact]
    public void Count_OnAnObject_FailsNamingTheType() =>
        Check("count", "{'a':1}", "1").Should().Contain("count applies to an array");

    #endregion

    #region Operands

    [Theory]
    [InlineData("exists", "true", null)]
    [InlineData("exists", "'yes'", "takes true or false")]
    [InlineData("gt", "5", null)]
    [InlineData("gt", "'5'", "takes a number")]
    [InlineData("in", "['a']", null)]
    [InlineData("in", "'a'", "takes a list")]
    [InlineData("count", "3", null)]
    [InlineData("count", "-1", "takes a whole number of zero or more")]
    [InlineData("count", "2.5", "takes a whole number of zero or more")]
    [InlineData("startsWith", "5", "takes text")]
    [InlineData("matches", "'^a'", null)]
    [InlineData("contains", "{'a':1}", "takes a text or a number or a boolean")]
    public void ValidateOperand_SuitableAndUnsuitableOperandPerOperator_ReportsWhatIsWrongOrNull(string op, string operand, string? problem) =>
        AssertionOperators.ValidateOperand(op, JToken.Parse(operand)).Should().Be(problem);

    [Fact]
    public void ValidateOperand_UnclosedBracketRegex_SaysItIsNotAValidRegularExpression() =>
        AssertionOperators.ValidateOperand("matches", new JValue("[")).Should().StartWith("is not a valid regular expression");

    [Fact]
    public void Names_AllRegisteredOperators_AreTheDocumentedVocabulary() =>
        AssertionOperators.Names.Should().BeEquivalentTo(
            "exists", "eq", "ne", "gt", "gte", "lt", "lte", "contains", "in", "matches", "startsWith", "endsWith", "count");

    #endregion

    [Theory]
    [InlineData("gt", "9007199254740993", "9007199254740992")]
    [InlineData("lt", "9007199254740992", "9007199254740993")]
    [InlineData("gte", "123456789012345678901234567890", "123456789012345678901234567889")]
    public void Evaluate_IntegersBeyondDoublePrecision_CompareExactly(string op, string actual, string operand) =>
        Check(op, actual, operand).Should().BeNull();

    [Theory]
    [InlineData("gt", "18446744073709551615", "1.5")]
    [InlineData("lt", "1.5", "18446744073709551615")]
    public void Evaluate_IntegerBeyondLongAgainstAFloat_Compares(string op, string actual, string operand) =>
        Check(op, actual, operand).Should().BeNull();
}
