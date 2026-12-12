using System.Globalization;

namespace ConfIT.UnitTest.Variable;

public class ValueGeneratorsTests
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(5);

    private static DateTimeOffset ParseIso(JToken token) =>
        DateTimeOffset.Parse(token.Value<string>()!, CultureInfo.InvariantCulture);

    #region Values

    [Fact]
    public void Generate_Uuid_ReturnsAValidUuidString()
    {
        // When
        var result = ValueGenerators.Generate("$uuid");

        // Then
        result.Type.Should().Be(JTokenType.String);
        Guid.TryParse(result.Value<string>(), out _).Should().BeTrue();
    }

    [Fact]
    public void Generate_UuidTwice_ReturnsDifferentValues()
    {
        // When
        var first  = ValueGenerators.Generate("$uuid");
        var second = ValueGenerators.Generate("$uuid");

        // Then
        first.Value<string>().Should().NotBe(second.Value<string>());
    }

    [Fact]
    public void Generate_Now_ReturnsIsoUtcTimeCloseToTheCurrentTime()
    {
        // When
        var result = ValueGenerators.Generate("$now");

        // Then
        result.Type.Should().Be(JTokenType.String);
        result.Value<string>().Should().MatchRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$");
        ParseIso(result).Should().BeCloseTo(DateTimeOffset.UtcNow, Tolerance);
    }

    [Theory]
    [InlineData("+1d", 86400)]
    [InlineData("-2h", -7200)]
    [InlineData("+30m", 1800)]
    [InlineData("+10s", 10)]
    [InlineData("-1d", -86400)]
    public void Generate_NowWithOffset_ReturnsTheShiftedTime(string offset, int expectedSeconds)
    {
        // When
        var result = ValueGenerators.Generate($"$now({offset})");

        // Then
        ParseIso(result).Should().BeCloseTo(DateTimeOffset.UtcNow.AddSeconds(expectedSeconds), Tolerance);
    }

    [Fact]
    public void Generate_Timestamp_ReturnsUnixSecondsAsANumber()
    {
        // When
        var result = ValueGenerators.Generate("$timestamp");

        // Then
        result.Type.Should().Be(JTokenType.Integer);
        result.Value<long>().Should().BeInRange(
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 5,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 5);
    }

    [Fact]
    public void Generate_RandomInt_ReturnsANumberInsideTheInclusiveRange()
    {
        // When
        var results = Enumerable.Range(0, 300).Select(_ => ValueGenerators.Generate("$randomInt(1,5)")).ToList();

        // Then
        results.Should().OnlyContain(token => token.Type == JTokenType.Integer);
        results.Select(token => token.Value<int>()).Should().OnlyContain(value => value >= 1 && value <= 5);
        results.Select(token => token.Value<int>()).Distinct().Should().BeEquivalentTo(new[] { 1, 2, 3, 4, 5 });
    }

    [Theory]
    [InlineData("$randomInt(7,7)", 7)]
    [InlineData("$randomInt(-3,-3)", -3)]
    [InlineData("$randomInt( 4 , 4 )", 4)]
    public void Generate_RandomIntWithEqualBounds_ReturnsThatNumber(string reference, int expected)
    {
        // When
        var result = ValueGenerators.Generate(reference);

        // Then
        result.Value<int>().Should().Be(expected);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(64)]
    public void Generate_RandomString_ReturnsLettersAndDigitsOfTheRequestedLength(int length)
    {
        // When
        var result = ValueGenerators.Generate($"$randomString({length})");

        // Then
        result.Type.Should().Be(JTokenType.String);
        result.Value<string>().Should().MatchRegex($"^[A-Za-z0-9]{{{length}}}$");
    }

    [Fact]
    public void Generate_RandomEmail_ReturnsAUniqueAddressAtExampleDotCom()
    {
        // When
        var first  = ValueGenerators.Generate("$randomEmail").Value<string>()!;
        var second = ValueGenerators.Generate("$randomEmail").Value<string>()!;

        // Then
        first.Should().EndWith("@example.com");
        first.Should().NotBe(second);
    }

    [Fact]
    public void Generate_RandomEmail_SatisfiesTheIsEmailMatcher()
    {
        // Given
        var email    = ValueGenerators.Generate("$randomEmail");
        var actual   = new JObject { ["email"] = email };
        var matcher  = new Matcher { Semantic = new Dictionary<string, string> { ["email"] = "isEmail" } };

        // When
        var result = ResultMatcher.MatchResponseBody(actual, new JObject(), matcher);

        // Then
        result.Passed.Should().BeTrue(result.Description);
    }

    #endregion

    #region Errors

    [Fact]
    public void Generate_UnknownGenerator_NamesItAndListsTheSupportedOnes()
    {
        // When
        Action act = () => ValueGenerators.Generate("$uuidd");

        // Then
        act.Should().Throw<InvalidGeneratorException>()
            .Which.Message.Should().Contain("'$uuidd'")
            .And.Contain("Supported generators:")
            .And.Contain("$uuid").And.Contain("$now").And.Contain("$timestamp")
            .And.Contain("$randomInt").And.Contain("$randomString")
            .And.Contain("$randomEmail").And.Contain("$runId");
    }

    [Theory]
    [InlineData("$randomInt(5,1)", "'$randomInt(5,1)'", "minimum (5) exceeds the maximum (1)")]
    [InlineData("$randomInt(a,b)", "'$randomInt(a,b)'", "arguments must be integers")]
    [InlineData("$randomInt(1)", "'$randomInt(1)'", "arguments must be integers")]
    [InlineData("$randomInt", "'$randomInt'", "arguments must be integers")]
    [InlineData("$randomInt(1,99999999999)", "'$randomInt(1,99999999999)'", "arguments must be integers")]
    [InlineData("$randomString(0)", "'$randomString(0)'", "positive integer, got '0'")]
    [InlineData("$randomString(-3)", "'$randomString(-3)'", "positive integer, got '-3'")]
    [InlineData("$randomString(x)", "'$randomString(x)'", "positive integer, got 'x'")]
    [InlineData("$randomString", "'$randomString'", "length is required")]
    [InlineData("$uuid(5)", "'$uuid(5)'", "takes no arguments, got '5'")]
    [InlineData("$now(1d)", "'$now(1d)'", "sign, an integer and a unit of s, m, h or d")]
    [InlineData("$now(+1w)", "'$now(+1w)'", "sign, an integer and a unit of s, m, h or d")]
    public void Generate_ArgumentsMissingMalformedOrOutOfRange_NamesTheGeneratorAndTheProblem(string reference, string quotedName, string reason)
    {
        // When
        Action act = () => ValueGenerators.Generate(reference);

        // Then
        act.Should().Throw<InvalidGeneratorException>()
            .Which.Message.Should().Contain(quotedName).And.Contain(reason);
    }

    [Fact]
    public void Generate_NowWithAnOffsetBeyondTheCalendar_NamesTheGeneratorInsteadOfOverflowing()
    {
        // When
        Action act = () => ValueGenerators.Generate("$now(+99999999d)");

        // Then
        act.Should().Throw<InvalidGeneratorException>().Which.Message.Should().Contain("'$now(+99999999d)'");
    }

    #endregion

    [Theory]
    [InlineData("$uuid", true)]
    [InlineData("$", true)]
    [InlineData("userId", false)]
    [InlineData("Test.userId", false)]
    public void IsGenerator_Reference_IsTrueOnlyForTheDollarPrefix(string reference, bool expected) =>
        ValueGenerators.IsGenerator(reference).Should().Be(expected);
}

/// <summary>
///     <c>CONFIT_RUN_ID</c> is a process-wide environment variable, so these tests share one collection and
///     therefore never overlap with each other.
/// </summary>
[Collection("RunIdEnvironment")]
public class RunIdGeneratorTests
{
    private const string Variable = "CONFIT_RUN_ID";

    private static void WithRunId(string? value, Action body)
    {
        var original = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, value);
            body();
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, original);
        }
    }

    [Fact]
    public void Generate_RunIdWithoutConfiguration_IsStableWithinTheProcess() =>
        WithRunId(null, () =>
        {
            // When
            var first  = ValueGenerators.Generate("$runId").Value<string>();
            var second = ValueGenerators.Generate("$runId").Value<string>();

            // Then
            first.Should().Be(second);
            first.Should().MatchRegex("^[0-9a-f]{12}$");
        });

    [Fact]
    public void Generate_RunIdWithConfiguredValue_ReturnsIt() =>
        WithRunId("ci-123", () =>
            ValueGenerators.Generate("$runId").Value<string>().Should().Be("ci-123"));

    [Fact]
    public void Generate_RunIdWithBlankConfiguration_FallsBackToTheProcessValue() =>
        WithRunId("  ", () =>
            ValueGenerators.Generate("$runId").Value<string>().Should().MatchRegex("^[0-9a-f]{12}$"));
}
