using ConfIT.Runner.Http;

namespace ConfIT.UnitTest.Reporting;

/// <summary>
///     What one test prints, byte for byte. The expected text is built with <see cref="TestColor" />, so the tests hold
///     with colours on, with <c>NO_COLOR</c> set and with <c>TERM=dumb</c>.
/// </summary>
public class TestConsoleTests
{
    private const string HeavyRule = "══════════════════════════════════════════════════════";
    private const string LightRule = "──────────────────────────────────────────────────────";

    private static readonly string NewLine = Environment.NewLine;

    private static (TestConsole Console, StringWriter Output) Build()
    {
        var output = new StringWriter();
        return (new TestConsole(() => output), output);
    }

    private static string Block(params string[] lines) => string.Join(NewLine, lines) + NewLine;

    private static TestCase TestWith(Matcher? matcher = null, List<string>? tags = null) => new()
    {
        Tags = tags,
        Api  = new TestApi
        {
            Request  = new HttpTestRequest { Method = "GET", Path = "/x" },
            Response = new HttpTestResponse { StatusCode = 200, Matcher = matcher }
        }
    };

    #region Blocks

    [Fact]
    public void Flush_HeaderAndFooter_WritesBothRulesAroundTheTestName()
    {
        // Given
        var (console, output) = Build();

        // When
        console.Header("Create user");
        console.Footer();
        console.Flush();

        // Then
        output.ToString().Should().Be(Block(
            TestColor.Structure(HeavyRule),
            $"  {TestColor.Structure("▶")}  {TestColor.Emphasis("Create user")}",
            TestColor.Structure(HeavyRule),
            string.Empty,
            TestColor.Subtle(LightRule),
            string.Empty));
    }

    [Fact]
    public void Comparison_NoMatchersAndNoTags_PrintsTheActualAndTheExpectedBody()
    {
        // Given
        var (console, output) = Build();

        // When
        console.Comparison(JToken.Parse("""{"a":1}"""), JToken.Parse("""{"a":2}"""), TestWith());
        console.Flush();

        // Then
        output.ToString().Should().Be(Block(
            $"{TestColor.Info("Actual:")}   {JToken.Parse("""{"a":1}""")}",
            string.Empty,
            $"{TestColor.Expected("Expected:")} {JToken.Parse("""{"a":2}""")}",
            string.Empty));
    }

    [Fact]
    public void Comparison_MatchersAndTags_PrintsEachOnItsOwnLineInOrder()
    {
        // Given
        var (console, output) = Build();
        var matcher = new Matcher
        {
            Semantic = new Dictionary<string, string> { ["id"] = "isUuid", ["when"] = "isIsoDate" },
            Pattern  = new Dictionary<string, string> { ["code"] = "^A" },
            Ignore   = ["a", "b"]
        };

        // When
        console.Comparison(JValue.CreateNull(), null, TestWith(matcher, ["smoke", "user"]));
        console.Flush();

        // Then
        output.ToString().Should().Be(Block(
            $"{TestColor.Info("Actual:")}   {JValue.CreateNull()}",
            string.Empty,
            $"{TestColor.Expected("Expected:")} ",
            TestColor.Subtle("Semantic: {id : isUuid, when : isIsoDate}"),
            TestColor.Subtle("Pattern:  {code : ^A}"),
            TestColor.Subtle("Ignore:   {a, b}"),
            TestColor.Subtle("Tags:     {smoke, user}"),
            string.Empty));
    }

    [Fact]
    public void AttemptsExhausted_AfterRetries_PrintsTheLeadInToTheLastError()
    {
        // Given
        var (console, output) = Build();

        // When
        console.AttemptsExhausted(3);
        console.Flush();

        // Then
        output.ToString().Should().Be(Block(TestColor.Error("Failed after 3 attempts; the last attempt's error follows")));
    }

    [Fact]
    public void Failure_NoRequestWasAttempted_PrintsNothing()
    {
        // Given
        var (console, output) = Build();

        // When
        console.Failure(new HttpExchange(new HeaderRedactor(null, null)));
        console.Flush();

        // Then
        output.ToString().Should().BeEmpty();
    }

    #endregion

    #region Buffering

    [Fact]
    public void Skipped_WithoutAFlush_WritesNothing()
    {
        // Given
        var (console, output) = Build();

        // When
        console.Skipped("  ⏭  Skipping: A");

        // Then
        output.ToString().Should().BeEmpty();
    }

    [Fact]
    public void Flush_AfterASkipThenABlock_WritesTheSkipLineFirstInTheSameWrite()
    {
        // Given
        var (console, output) = Build();
        console.Skipped("  ⏭  Skipping: A");

        // When
        console.Footer();
        console.Flush();

        // Then
        output.ToString().Should().Be(Block(
            TestColor.Subtle("  ⏭  Skipping: A"),
            TestColor.Subtle(LightRule),
            string.Empty));
    }

    [Fact]
    public void Flush_CalledTwice_WritesEachLineOnce()
    {
        // Given
        var (console, output) = Build();
        console.Skipped("once");

        // When
        console.Flush();
        console.Flush();

        // Then
        output.ToString().Should().Be(Block(TestColor.Subtle("once")));
    }

    [Fact]
    public void Flush_WriterReplacedAfterConstruction_WritesToTheWriterOfThatMoment()
    {
        // Given
        var first   = new StringWriter();
        var second  = new StringWriter();
        var writer  = first;
        var console = new TestConsole(() => writer);
        console.Skipped("line");

        // When
        writer = second;
        console.Flush();

        // Then
        first.ToString().Should().BeEmpty();
        second.ToString().Should().Be(Block(TestColor.Subtle("line")));
    }

    #endregion
}
