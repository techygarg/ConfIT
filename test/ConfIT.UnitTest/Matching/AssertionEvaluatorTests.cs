namespace ConfIT.UnitTest.Matching;

public class AssertionEvaluatorTests
{
    private static AssertRule Rule(string path, bool each = false, params (string Operator, string Operand)[] operators) =>
        new()
        {
            Path = path,
            Each = each,
            Operators = operators.ToDictionary(op => op.Operator, op => JToken.Parse(op.Operand))
        };

    private static JObject Document(string body, string headers = "{}", int status = 200) =>
        new() { ["body"] = JToken.Parse(body), ["headers"] = JToken.Parse(headers), ["statusCode"] = status };

    private static IReadOnlyList<string> Evaluate(JObject document, params AssertRule[] rules) =>
        AssertionEvaluator.Evaluate(rules, document);

    #region Validate

    [Fact]
    public void Validate_PathWithoutADollar_NamesTheProblem()
    {
        var act = () => AssertionEvaluator.Validate([Rule("body.id", false, ("eq", "1"))]);
        act.Should().Throw<ArgumentException>().WithMessage("*needs a 'path' that starts with $*");
    }

    [Fact]
    public void Validate_EntryWithoutAnOperator_ListsTheValidOnes()
    {
        var act = () => AssertionEvaluator.Validate([Rule("$.body.id")]);
        act.Should().Throw<ArgumentException>().WithMessage("*has no operator. Valid operators: *eq*");
    }

    [Fact]
    public void Validate_UnknownOperator_NamesItAndListsTheValidOnes()
    {
        var act = () => AssertionEvaluator.Validate([Rule("$.body.name", false, ("startWith", "'A'"))]);
        act.Should().Throw<ArgumentException>()
            .WithMessage("Unknown assertion operator 'startWith' in matcher.assert for path '$.body.name'. Valid operators: exists, eq, ne, gt, gte, lt, lte, contains, in, matches, startsWith, endsWith, count*");
    }

    [Fact]
    public void Validate_OperandOfTheWrongKind_NamesPathOperatorAndOperand()
    {
        var act = () => AssertionEvaluator.Validate([Rule("$.body.age", false, ("gt", "'many'"))]);
        act.Should().Throw<ArgumentException>().WithMessage("matcher.assert path '$.body.age': operator 'gt' takes a number, got \"many\"");
    }

    [Fact]
    public void Validate_BrokenJsonPath_SaysItIsNotAValidJsonPath()
    {
        var act = () => AssertionEvaluator.Validate([Rule("$.body[?(", false, ("exists", "true"))]);
        act.Should().Throw<ArgumentException>().WithMessage("*is not a valid JSONPath*");
    }

    [Fact]
    public void Validate_WellFormedEntries_DoNotThrow() =>
        ((Action)(() => AssertionEvaluator.Validate([Rule("$.body.items[*].age", true, ("gt", "18"), ("lt", "99"))])))
            .Should().NotThrow();

    #endregion

    #region Evaluate

    [Fact]
    public void Evaluate_SeveralOperatorsInOneEntry_AllMustHold()
    {
        // Given
        var rule = Rule("$.body.age", false, ("gte", "1"), ("lt", "100"));

        // Then
        Evaluate(Document("{'age': 30}"), rule).Should().BeEmpty();
        Evaluate(Document("{'age': 150}"), rule).Should().ContainSingle().Which.Should().Contain(" lt ").And.NotContain(" gte ");
    }

    [Fact]
    public void Evaluate_HeaderAndStatusPaths_AreAddressable()
    {
        // When
        var failures = Evaluate(Document("{}", "{'location': '/api/user/42'}", 201),
            Rule("$.headers.location", false, ("startsWith", "'/api/user/'")),
            Rule("$.statusCode", false, ("eq", "201")));

        // Then
        failures.Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_StartsWithAnotherPrefix_FailureNamesPathOperatorOperandAndActual() =>
        Evaluate(Document("{'name': 'Alice'}"), Rule("$.body.name", false, ("startsWith", "'Bo'")))
            .Should().Equal("Assert $.body.name startsWith \"Bo\": expected it to start with \"Bo\", actual \"Alice\"");

    [Fact]
    public void Evaluate_PathSelectingNothing_FailsSayingSo() =>
        Evaluate(Document("{}"), Rule("$.body.id", false, ("eq", "1")))
            .Should().Equal("Assert $.body.id eq 1: the path selected no value");

    [Fact]
    public void Evaluate_ExistsTrueOnAPresentValueAndFalseOnAnAbsentOne_Holds()
    {
        // Then
        Evaluate(Document("{'id': 1}"), Rule("$.body.id", false, ("exists", "true"))).Should().BeEmpty();
        Evaluate(Document("{}"), Rule("$.body.deletedAt", false, ("exists", "false"))).Should().BeEmpty();
        Evaluate(Document("{'deletedAt': null}"), Rule("$.body.deletedAt", false, ("exists", "false"))).Should().ContainSingle();
    }

    [Fact]
    public void Evaluate_EachOverEveryItem_ReportsTheItemThatFailsWithItsLocation()
    {
        // When
        var failures = Evaluate(Document("{'items': [{'age': 30}, {'age': 17}, {'age': 40}]}"),
            Rule("$.body.items[*].age", true, ("gt", "18")));

        // Then
        failures.Should().Equal("Assert $.body.items[*].age gt 18 (at $.body.items[1].age): expected > 18, actual 17");
    }

    [Fact]
    public void Evaluate_EachOverNoValues_Passes() =>
        Evaluate(Document("{'items': []}"), Rule("$.body.items[*].age", true, ("gt", "18"))).Should().BeEmpty();

    [Fact]
    public void Evaluate_SeveralValuesWithoutEach_ThrowsNamingThePathAndTheCount()
    {
        var act = () => Evaluate(Document("{'items': [{'age': 1}, {'age': 2}]}"), Rule("$.body.items[*].age", false, ("gt", "0")));
        act.Should().Throw<InvalidOperationException>().WithMessage(
            "matcher.assert path '$.body.items[*].age' selected 2 values; add 'each: true' to require every one to satisfy the operators");
    }

    [Fact]
    public void Evaluate_ExistsOverSeveralValuesWithoutEach_IsAllowed() =>
        Evaluate(Document("{'items': [{'age': 1}, {'age': 2}]}"), Rule("$.body.items[*].age", false, ("exists", "true"))).Should().BeEmpty();

    [Fact]
    public void Evaluate_NoRules_ReturnsNothing() =>
        AssertionEvaluator.Evaluate(null, Document("{}")).Should().BeEmpty();

    #endregion

    #region Secret headers

    // A failure about a value under $.headers of a secret header says which entry failed, never a value.

    private static bool SetCookieIsSecret(string name) => name.Equals("set-cookie", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> EvaluateWithSecrets(JObject document, params AssertRule[] rules) =>
        AssertionEvaluator.Evaluate(rules, document, SetCookieIsSecret);

    [Fact]
    public void Evaluate_OperatorFailsOnASecretHeader_ShowsNeitherTheValueNorTheOperand()
    {
        // When
        var failures = EvaluateWithSecrets(
            Document("{}", """{ "set-cookie": "session=r3al" }"""),
            Rule("$.headers['set-cookie']", false, ("eq", "\"session=0ther\"")));

        // Then
        failures.Should().ContainSingle().Which.Should().StartWith("Assert $.headers['set-cookie'] eq")
            .And.NotContain("r3al").And.NotContain("0ther");
    }

    [Fact]
    public void Evaluate_ExistsFalseOnAPresentSecretHeader_DoesNotShowTheValue()
    {
        // When
        var failures = EvaluateWithSecrets(
            Document("{}", """{ "set-cookie": "session=r3al" }"""),
            Rule("$.headers['set-cookie']", false, ("exists", "false")));

        // Then
        failures.Should().ContainSingle().Which.Should().Contain("expected no value").And.NotContain("r3al");
    }

    [Fact]
    public void Evaluate_OperatorFailsOnTheHeadersObjectHoldingASecretHeader_ShowsNeitherItNorTheOperand()
    {
        // When
        var failures = EvaluateWithSecrets(
            Document("{}", """{ "set-cookie": "session=r3al", "location": "/b" }"""),
            Rule("$.headers", false, ("eq", """{ "set-cookie": "session=0ther" }""")));

        // Then
        failures.Should().ContainSingle().Which.Should().StartWith("Assert $.headers eq")
            .And.Contain("set-cookie").And.NotContain("r3al").And.NotContain("0ther");
    }

    [Fact]
    public void Evaluate_ExistsFalseOnTheHeadersObjectHoldingASecretHeader_DoesNotShowIt()
    {
        // When
        var failures = EvaluateWithSecrets(
            Document("{}", """{ "set-cookie": "session=r3al" }"""),
            Rule("$.headers", false, ("exists", "false")));

        // Then
        failures.Should().ContainSingle().Which.Should().Contain("expected no value").And.NotContain("r3al");
    }

    [Fact]
    public void Evaluate_OperatorFailsOnTheWholeDocumentHoldingASecretHeader_DoesNotShowIt()
    {
        // When
        var failures = EvaluateWithSecrets(
            Document("{}", """{ "set-cookie": "session=r3al" }"""),
            Rule("$", false, ("matches", "\"^nothing$\"")));

        // Then
        failures.Should().ContainSingle().Which.Should().NotContain("r3al");
    }

    [Fact]
    public void Evaluate_OperatorFailsOnAHeaderThatIsNotSecret_StillShowsTheValue()
    {
        // When
        var failures = EvaluateWithSecrets(
            Document("{}", """{ "location": "/b" }"""),
            Rule("$.headers.location", false, ("eq", "\"/a\"")));

        // Then
        failures.Should().Equal("Assert $.headers.location eq \"/a\": expected \"/a\", actual \"/b\"");
    }

    [Fact]
    public void Evaluate_BodyFieldNamedLikeASecretHeader_StillShowsTheValue()
    {
        // When
        var failures = EvaluateWithSecrets(
            Document("""{ "headers": { "set-cookie": "from-the-body" } }"""),
            Rule("$.body.headers['set-cookie']", false, ("eq", "\"expected\"")));

        // Then
        failures.Should().ContainSingle().Which.Should().Contain("from-the-body");
    }

    #endregion

    #region Claiming

    [Fact]
    public void BodyPaths_BodyEntries_AreReturnedRelativeToTheBody() =>
        AssertionEvaluator.BodyPaths(new[]
        {
            Rule("$.body.id"), Rule("$.body.items[*].age"), Rule("$.body[0].id"),
            Rule("$.headers.location"), Rule("$.statusCode"), Rule("$.body"), Rule("$.bodyText")
        }).Should().Equal("$.id", "$.items[*].age", "$[0].id");

    #endregion
}
