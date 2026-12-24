using System.Globalization;

namespace ConfIT.UnitTest.Reporting;

/// <summary>
///     The end-of-run report, byte for byte. The expected text is built with <see cref="TestColor" />, so the tests hold
///     with colours on, with <c>NO_COLOR</c> set and with <c>TERM=dumb</c>.
/// </summary>
public class SuiteSummaryTests
{
    private const string HeavyRule = "══════════════════════════════════════════════════════";
    private const string LightRule = "──────────────────────────────────────────────────────";

    private static readonly string Blank = string.Empty;

    private static string Block(params string[] lines) => string.Join(Environment.NewLine, lines) + Environment.NewLine;

    private static string Print(params TestResult[] results)
    {
        var output = new StringWriter();
        SuiteSummary.Print(results, output);
        return output.ToString();
    }

    private static string[] Heading() =>
    [
        Blank,
        TestColor.Structure(HeavyRule),
        $"  {TestColor.Emphasis("Suite Summary")}",
        TestColor.Structure(HeavyRule),
        Blank
    ];

    [Fact]
    public void Print_PassedFailedAndLeftOutTestsInTwoFilesAndOneWithoutAFile_GroupsThemByFile()
    {
        // Given
        var results = new[]
        {
            new TestResult("Create user", TestRunStatus.Passed, TimeSpan.FromMilliseconds(1500), "a.yaml", null),
            new TestResult("Get user", TestRunStatus.Failed, TimeSpan.FromMilliseconds(250), "a.yaml", "expected 200, got 404"),
            new TestResult("Quick", TestRunStatus.Passed, TimeSpan.FromTicks(5000), "b.yaml", null),
            new TestResult("Delete", TestRunStatus.Skipped, null, "b.yaml", "depends on Create user"),
            new TestResult("Loose", TestRunStatus.Passed, null, null, null)
        };

        // When
        var text = Print(results);

        // Then
        text.Should().Be(Block([
            ..Heading(),
            $"  {TestColor.Info("a.yaml")}",
            $"    {TestColor.Expected("✓")}  {TestColor.Emphasis("Create user")}  {TestColor.Subtle("1.5s".PadLeft(8))}",
            $"    {TestColor.Error("✗")}  {TestColor.Error("Get user   ")}  {TestColor.Subtle("250ms".PadLeft(8))}",
            $"         {TestColor.Subtle("└─ expected 200, got 404")}",
            Blank,
            $"  {TestColor.Info("b.yaml")}",
            $"    {TestColor.Expected("✓")}  {TestColor.Emphasis("Quick      ")}  {TestColor.Subtle("< 1ms".PadLeft(8))}",
            $"    {TestColor.Subtle("⏭")}  {TestColor.Subtle("Delete     ")}  {new string(' ', 8)}",
            $"         {TestColor.Subtle("└─ depends on Create user")}",
            Blank,
            $"    {TestColor.Expected("✓")}  {TestColor.Emphasis("Loose      ")}  {new string(' ', 8)}",
            Blank,
            TestColor.Subtle(LightRule),
            $"  Total: 5   {TestColor.Expected("✓ 3 passed")}   {TestColor.Error("✗ 1 failed")}   {TestColor.Subtle("⏭ 1 skipped")}",
            TestColor.Subtle(LightRule),
            Blank
        ]));
    }

    [Fact]
    public void Print_OnlyPassedTests_ShowsTheFailedCountInTheSubtleColour()
    {
        // Given
        var result = new TestResult("Only", TestRunStatus.Passed, TimeSpan.FromMilliseconds(12), null, null);

        // When
        var text = Print(result);

        // Then
        text.Should().Be(Block([
            ..Heading(),
            $"    {TestColor.Expected("✓")}  {TestColor.Emphasis("Only")}  {TestColor.Subtle("12ms".PadLeft(8))}",
            Blank,
            TestColor.Subtle(LightRule),
            $"  Total: 1   {TestColor.Expected("✓ 1 passed")}   {TestColor.Subtle("✗ 0 failed")}   {TestColor.Subtle("⏭ 0 skipped")}",
            TestColor.Subtle(LightRule),
            Blank
        ]));
    }

    [Fact]
    public void Print_OnlyFailedTests_ShowsThePassedCountInTheSubtleColour()
    {
        // Given
        var result = new TestResult("Only", TestRunStatus.Failed, TimeSpan.FromMilliseconds(12), "f.yaml", null);

        // When
        var text = Print(result);

        // Then
        text.Should().Be(Block([
            ..Heading(),
            $"  {TestColor.Info("f.yaml")}",
            $"    {TestColor.Error("✗")}  {TestColor.Error("Only")}  {TestColor.Subtle("12ms".PadLeft(8))}",
            Blank,
            TestColor.Subtle(LightRule),
            $"  Total: 1   {TestColor.Subtle("✓ 0 passed")}   {TestColor.Error("✗ 1 failed")}   {TestColor.Subtle("⏭ 0 skipped")}",
            TestColor.Subtle(LightRule),
            Blank
        ]));
    }

    [Fact]
    public void Print_SecondsUnderACultureThatWritesACommaDecimal_WritesAPoint()
    {
        // Given
        var result  = new TestResult("Slow", TestRunStatus.Passed, TimeSpan.FromMilliseconds(1500), null, null);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");

        // When
        string text;
        try
        {
            text = Print(result);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        // Then
        text.Should().Contain("1.5s").And.NotContain("1,5s");
    }

    [Fact]
    public void Dispose_ConsoleOutRedirectedAfterTheCollectorWasBuilt_WritesToTheWriterOfThatMoment()
    {
        // Given
        var collector = new TestResultCollector();
        collector.Record("Only", TestRunStatus.Passed, TimeSpan.FromMilliseconds(1), "f.yaml");
        var original = Console.Out;
        var redirect = new StringWriter();

        // When
        Console.SetOut(redirect);
        try
        {
            collector.Dispose();
        }
        finally
        {
            Console.SetOut(original);
        }

        // Then
        redirect.ToString().Should().Contain("Suite Summary").And.Contain("Only");
    }
}
