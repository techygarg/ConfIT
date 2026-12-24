using System.Globalization;
using System.IO;

namespace ConfIT.Reporting;

/// <summary>
///     The end-of-run report on the console: the results grouped by the file they came from, each with its status,
///     duration and reason, then the totals. It only renders; <see cref="TestResultCollector" /> decides when and what.
/// </summary>
internal static class SuiteSummary
{
    private const int DurationWidth = 8;

    /// <summary>Writes the summary of a run's results to <paramref name="writer" />; the caller has at least one.</summary>
    internal static void Print(IReadOnlyList<TestResult> results, TextWriter writer)
    {
        var nameWidth = results.Max(r => r.Name.Length);

        WriteHeading(writer);

        foreach (var group in results.GroupBy(r => r.SourceFile ?? string.Empty))
            WriteGroup(writer, group, nameWidth);

        WriteTotals(writer, results);
    }

    private static void WriteHeading(TextWriter writer)
    {
        writer.WriteLine();
        writer.WriteLine(TestColor.Structure(TestConsole.HeavyRule));
        writer.WriteLine($"  {TestColor.Emphasis("Suite Summary")}");
        writer.WriteLine(TestColor.Structure(TestConsole.HeavyRule));
        writer.WriteLine();
    }

    // A file's name when the tests came from one, then a row for each, then a blank line.
    private static void WriteGroup(TextWriter writer, IGrouping<string, TestResult> group, int nameWidth)
    {
        if (!string.IsNullOrEmpty(group.Key))
            writer.WriteLine($"  {TestColor.Info(group.Key)}");

        foreach (var result in group)
            WriteRow(writer, result, nameWidth);

        writer.WriteLine();
    }

    private static void WriteRow(TextWriter writer, TestResult result, int nameWidth)
    {
        var (icon, label) = result.Status switch
        {
            TestRunStatus.Passed => (TestColor.Expected("✓"), TestColor.Emphasis(result.Name.PadRight(nameWidth))),
            TestRunStatus.Failed => (TestColor.Error("✗"), TestColor.Error(result.Name.PadRight(nameWidth))),
            _                    => (TestColor.Subtle("⏭"), TestColor.Subtle(result.Name.PadRight(nameWidth)))
        };
        var duration = result.Duration.HasValue
            ? TestColor.Subtle(FormatDuration(result.Duration.Value).PadLeft(DurationWidth))
            : new string(' ', DurationWidth);

        writer.WriteLine($"    {icon}  {label}  {duration}");

        if (result.Reason is not null)
            writer.WriteLine($"         {TestColor.Subtle($"└─ {result.Reason}")}");
    }

    private static void WriteTotals(TextWriter writer, IReadOnlyList<TestResult> results)
    {
        var passed  = results.Count(r => r.Status == TestRunStatus.Passed);
        var failed  = results.Count(r => r.Status == TestRunStatus.Failed);
        var skipped = results.Count(r => r.Status == TestRunStatus.Skipped);

        var passedLabel  = passed > 0
            ? TestColor.Expected($"✓ {passed} passed")
            : TestColor.Subtle($"✓ {passed} passed");
        var failedLabel  = failed > 0
            ? TestColor.Error($"✗ {failed} failed")
            : TestColor.Subtle($"✗ {failed} failed");
        var skippedLabel = TestColor.Subtle($"⏭ {skipped} skipped");

        writer.WriteLine(TestColor.Subtle(TestConsole.LightRule));
        writer.WriteLine($"  Total: {results.Count}   {passedLabel}   {failedLabel}   {skippedLabel}");
        writer.WriteLine(TestColor.Subtle(TestConsole.LightRule));
        writer.WriteLine();
    }

    private static string FormatDuration(TimeSpan d)
    {
        if (d.TotalMilliseconds < 1) return "< 1ms";
        if (d.TotalSeconds < 1) return $"{(int)d.TotalMilliseconds}ms";
        return $"{d.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)}s";   // a point on every machine
    }
}
