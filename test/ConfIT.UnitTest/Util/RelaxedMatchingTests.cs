namespace ConfIT.UnitTest.Util;

/// <summary>
///     <c>matcher.mode: subset</c> and <c>matcher.arrayOrder: any</c> through <see cref="ResultMatcher.MatchResponseBody" />:
///     which responses pass, and that a failure still names the field that differs.
/// </summary>
public class RelaxedMatchingTests
{
    private static readonly Matcher Subset = new() { Mode = "subset" };
    private static readonly Matcher AnyOrder = new() { ArrayOrder = "any" };
    private static readonly Matcher SubsetAnyOrder = new() { Mode = "subset", ArrayOrder = "any" };

    private static MatchResult Match(string actual, string expected, Matcher? matcher) =>
        ResultMatcher.MatchResponseBody(JToken.Parse(actual), JToken.Parse(expected), matcher);

    #region Subset

    [Fact]
    public void Subset_ExtraFieldsAtTheTopLevel_Passes() =>
        Match("{'id': 7, 'name': 'Alice', 'address': {'city': 'Paris'}}", "{'name': 'Alice'}", Subset)
            .Passed.Should().BeTrue();

    [Fact]
    public void Subset_ExtraFieldsInANestedObject_Passes() =>
        Match("{'address': {'city': 'Paris', 'zip': '75001'}}", "{'address': {'city': 'Paris'}}", Subset)
            .Passed.Should().BeTrue();

    [Fact]
    public void Subset_ExtraFieldsInsideArrayElements_Passes() =>
        Match("{'items': [{'id': 1, 'n': 'a'}, {'id': 2, 'n': 'b'}]}", "{'items': [{'id': 1}, {'id': 2}]}", Subset)
            .Passed.Should().BeTrue();

    [Fact]
    public void Strict_ExtraFields_FailsAndReportsThem()
    {
        // When
        var result = Match("{'id': 7, 'name': 'Alice'}", "{'name': 'Alice'}", null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("id");
    }

    [Fact]
    public void Subset_ExplicitStrict_BehavesLikeTheDefault() =>
        Match("{'id': 7, 'name': 'Alice'}", "{'name': 'Alice'}", new Matcher { Mode = "strict" })
            .Passed.Should().BeFalse();

    [Fact]
    public void Subset_ValueDiffers_NamesTheFieldWithExpectedAndActual()
    {
        // When
        var result = Match("{'id': 7, 'name': 'Alice'}", "{'name': 'Bob'}", Subset);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("name").And.Contain("Bob").And.Contain("Alice");
    }

    [Fact]
    public void Subset_NestedValueDiffers_NamesTheDottedPath() =>
        Match("{'address': {'city': 'Lyon', 'zip': '1'}}", "{'address': {'city': 'Paris'}}", Subset)
            .Description.Should().Contain("address.city").And.Contain("Paris").And.Contain("Lyon");

    [Fact]
    public void Subset_ExpectedFieldMissingFromTheResponse_NamesItAsMissing() =>
        Match("{'name': 'Alice'}", "{'name': 'Alice', 'email': 'a@b.c'}", Subset)
            .Description.Should().Contain("email").And.Contain("missing");

    [Fact]
    public void Subset_ExpectedNullFieldMissingFromTheResponse_Fails() =>
        Match("{'name': 'Alice'}", "{'name': 'Alice', 'deletedAt': null}", Subset).Passed.Should().BeFalse();

    [Fact]
    public void Subset_ArrayWithAnExtraElement_StillFailsBecauseLengthsAreKept() =>
        Match("{'tags': ['a', 'b', 'c']}", "{'tags': ['a', 'b']}", Subset).Passed.Should().BeFalse();

    [Fact]
    public void Subset_EmptyExpectedObject_MatchesAnyObject() =>
        Match("{'id': 7}", "{}", Subset).Passed.Should().BeTrue();

    [Fact]
    public void Subset_WithIgnorePatternAndSemanticMatchers_StillAppliesThem()
    {
        // Given
        var matcher = new Matcher
        {
            Mode     = "subset",
            Ignore   = ["createdAt"],
            Pattern  = new Dictionary<string, string> { ["ref"] = "^A-" },
            Semantic = new Dictionary<string, string> { ["id"] = "isUuid" }
        };

        // When
        var result = Match(
            "{'id': '3f2504e0-4f89-11d3-9a0c-0305e82c3301', 'ref': 'A-1', 'createdAt': 'now', 'extra': 1, 'name': 'x'}",
            "{'name': 'x'}", matcher);

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    #endregion

    #region Array order

    [Fact]
    public void AnyOrder_ObjectsInADifferentOrder_Passes() =>
        Match("{'items': [{'id': 1}, {'id': 2}]}", "{'items': [{'id': 2}, {'id': 1}]}", AnyOrder).Passed.Should().BeTrue();

    [Fact]
    public void AnyOrder_DuplicatesAreCounted_SoDifferentMultisetsFail() =>
        Match("[1, 2, 2]", "[1, 1, 2]", AnyOrder).Passed.Should().BeFalse();

    [Fact]
    public void AnyOrder_SameMultisetWithDuplicates_Passes() =>
        Match("[2, 1, 2]", "[1, 2, 2]", AnyOrder).Passed.Should().BeTrue();

    [Fact]
    public void AnyOrder_NestedArraysInADifferentOrder_Passes() =>
        Match("{'items': [{'tags': ['a', 'b']}]}", "{'items': [{'tags': ['b', 'a']}]}", AnyOrder).Passed.Should().BeTrue();

    [Fact]
    public void AnyOrder_WithSubset_MatchesElementsUnderSubsetRules() =>
        Match("[{'id': 1, 'n': 'a'}, {'id': 2, 'n': 'b'}]", "[{'id': 2}, {'id': 1}]", SubsetAnyOrder).Passed.Should().BeTrue();

    [Fact]
    public void AnyOrder_SubsetWhereOneActualElementCouldServeSeveralExpectedOnes_FindsThePairing()
    {
        // Given — {'a':1} fits both actual elements; {'a':1,'b':2} fits only the first. First-fit would give the
        // first actual element to {'a':1} and leave {'a':1,'b':2} without a partner.
        var result = Match("[{'a': 1, 'b': 2}, {'a': 1, 'b': 3}]", "[{'a': 1}, {'a': 1, 'b': 2}]", SubsetAnyOrder);

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    [Fact]
    public void Ordered_DifferentOrder_StillFailsAsToday() =>
        Match("[1, 2]", "[2, 1]", null).Passed.Should().BeFalse();

    [Fact]
    public void Ordered_ExplicitlyNamed_ComparesByPosition() =>
        Match("[1, 2]", "[2, 1]", new Matcher { ArrayOrder = "ordered" }).Passed.Should().BeFalse();

    [Fact]
    public void AnyOrder_RootArrayOfScalars_Passes() =>
        Match("['b', 'a', 'c']", "['a', 'b', 'c']", AnyOrder).Passed.Should().BeTrue();

    #endregion

    #region Failures stay specific

    [Fact]
    public void AnyOrder_ElementWithOneWrongField_NamesTheFieldWithExpectedAndActual()
    {
        // When
        var result = Match(
            "[{'id': 2, 'n': 'b'}, {'id': 1, 'n': 'X'}]", "[{'id': 1, 'n': 'a'}, {'id': 2, 'n': 'b'}]", AnyOrder);

        // Then — the element is paired with its closest counterpart, named by its id, and diffed field by field
        result.Passed.Should().BeFalse();
        result.Failures.Should().HaveCount(2);
        result.Failures[0].Should().Be(
            "Array '(root)': expected element {\"id\":1,\"n\":\"a\"} has no exact counterpart; " +
            "its closest match in the response is {\"id\":1,\"n\":\"X\"}");
        result.Failures[1].Should().Contain("[0].n").And.Contain("\"a\"").And.Contain("\"X\"");
    }

    [Fact]
    public void AnyOrder_ExpectedElementWithNoCounterpart_NamesTheArrayAndShowsTheElement()
    {
        // When
        var result = Match("{'items': [{'id': 1}, {'id': 2}]}", "{'items': [{'id': 1}, {'id': 2}, {'id': 3}]}", AnyOrder);

        // Then
        result.Failures.Should().ContainSingle().Which.Should()
            .Be("Array 'items': expected element has no counterpart in the response: {\"id\":3}");
    }

    [Fact]
    public void AnyOrder_ResponseElementThatWasNotExpected_NamesTheArrayAndShowsTheElement()
    {
        // When
        var result = Match("{'items': [{'id': 1}, {'id': 2}]}", "{'items': [{'id': 1}]}", AnyOrder);

        // Then
        result.Failures.Should().ContainSingle().Which.Should()
            .Be("Array 'items': the response has an element that was not expected: {\"id\":2}");
    }

    [Fact]
    public void AnyOrder_UnrelatedElement_IsReportedAsUnpairedInsteadOfDiffedAgainstAnother()
    {
        // When
        var result = Match("[{'id': 1}, {'id': 2}]", "[{'id': 3}]", AnyOrder);

        // Then
        result.Failures.Should().HaveCount(3);
        result.Failures[0].Should().Contain("(root)").And.Contain("expected element has no counterpart").And.Contain("{\"id\":3}");
    }

    #endregion

    #region Inputs are left alone

    [Fact]
    public void RelaxedMatching_LeavesBothBodiesAsTheyWere()
    {
        // Given
        var actual   = JToken.Parse("[{'id': 2, 'extra': 1}, {'id': 1, 'extra': 2}]");
        var expected = JToken.Parse("[{'id': 1}, {'id': 2}, {'id': 3}]");
        var actualBefore   = actual.DeepClone();
        var expectedBefore = expected.DeepClone();

        // When
        ResultMatcher.MatchResponseBody(actual, expected, SubsetAnyOrder);

        // Then
        JToken.DeepEquals(actual, actualBefore).Should().BeTrue();
        JToken.DeepEquals(expected, expectedBefore).Should().BeTrue();
    }

    #endregion

    #region Moves in the default order

    [Fact]
    public void Ordered_ElementMovedFromTheStartToTheEnd_IsReportedAsAMoveWithBothPositions()
    {
        // When
        var result = Match(
            "{'items': [{'id': 1}, {'id': 2}, {'id': 3}]}", "{'items': [{'id': 2}, {'id': 3}, {'id': 1}]}", null);

        // Then
        result.Passed.Should().BeFalse();
        result.Description.Should().Contain("items").And.Contain("moved")
            .And.Contain("response position 0").And.Contain("expected position 2");
    }

    [Fact]
    public void Ordered_TwoScalarsSwapped_ReportsBothMovesAndNothingElse()
    {
        // When
        var result = Match("[1, 2, 3]", "[2, 1, 3]", null);

        // Then
        result.Failures.Should().Equal(
            "Array '(root)': an element moved: response position 0, expected position 1",
            "Array '(root)': an element moved: response position 1, expected position 0");
    }

    [Fact]
    public void Ordered_OneElementMovedAndAnotherWithAWrongField_ReportsTheMoveAndTheRealDifference()
    {
        // When — {id:1} is an exact match found at another position; {id:2} is not equal to its counterpart
        var result = Match("{'xs': [{'id': 1}, {'id': 2, 'n': 'X'}]}", "{'xs': [{'id': 2, 'n': 'b'}, {'id': 1}]}", null);

        // Then
        result.Failures.Should().HaveCount(2);
        result.Failures[0].Should().Be("Array 'xs': an element moved: response position 0, expected position 1");
        result.Failures[1].Should().Contain("xs[0].n").And.Contain("\"b\"").And.Contain("\"X\"");
    }

    [Fact]
    public void Ordered_MovedElementPlusAnExtraElement_ReportsTheMoveAndTheLengthDifference()
    {
        // When
        var result = Match("[3, 1, 2, 9]", "[1, 2, 3]", null);

        // Then
        result.Failures.Should().Contain(failure => failure.Contains("an element moved"));
        result.Failures.Should().Contain(failure => failure.Contains("Response body mismatch"));
    }

    [Fact]
    public void Ordered_MatchingArrays_RunNoMoveDetection() =>
        Match("[1, 2, 3]", "[1, 2, 3]", null).Passed.Should().BeTrue();

    #endregion
}
