namespace ConfIT.Reporting;

/// <summary>
///     The end-of-run report on the console: the results grouped by the file they came from, each with its status,
///     duration and reason, then the totals. It only renders; <see cref="TestResultCollector" /> decides when and what.
/// </summary>
internal static class SuiteSummary
{
    private const string Sep = "══════════════════════════════════════════════════════";
    private const string Div = "──────────────────────────────────────────────────────";

    /// <summary>Writes the summary of a run's results to the console; the caller has at least one.</summary>
    internal static void Print(IReadOnlyList<TestResult> results)
    {
        var passed    = results.Count(r => r.Status == TestRunStatus.Passed);
        var failed    = results.Count(r => r.Status == TestRunStatus.Failed);
        var skipped   = results.Count(r => r.Status == TestRunStatus.Skipped);
        var nameWidth = results.Max(r => r.Name.Length);

        Console.WriteLine();
        Console.WriteLine(TestColor.Structure(Sep));
        Console.WriteLine($"  {TestColor.Emphasis("Suite Summary")}");
        Console.WriteLine(TestColor.Structure(Sep));
        Console.WriteLine();

        var groups = results
            .GroupBy(r => r.SourceFile ?? string.Empty)
            .ToList();

        foreach (var group in groups)
        {
            if (!string.IsNullOrEmpty(group.Key))
                Console.WriteLine($"  {TestColor.Info(group.Key)}");

            foreach (var r in group)
            {
                var (icon, label) = r.Status switch
                {
                    TestRunStatus.Passed => (TestColor.Expected("✓"), TestColor.Emphasis(r.Name.PadRight(nameWidth))),
                    TestRunStatus.Failed => (TestColor.Error("✗"), TestColor.Error(r.Name.PadRight(nameWidth))),
                    _                   => (TestColor.Subtle("⏭"), TestColor.Subtle(r.Name.PadRight(nameWidth)))
                };
                var duration = r.Duration.HasValue
                    ? TestColor.Subtle(FormatDuration(r.Duration.Value).PadLeft(8))
                    : new string(' ', 8);

                Console.WriteLine($"    {icon}  {label}  {duration}");

                if (r.Reason is not null)
                    Console.WriteLine($"         {TestColor.Subtle($"└─ {r.Reason}")}");
            }

            Console.WriteLine();
        }

        Console.WriteLine(TestColor.Subtle(Div));

        var passedLabel  = passed > 0
            ? TestColor.Expected($"✓ {passed} passed")
            : TestColor.Subtle($"✓ {passed} passed");
        var failedLabel  = failed > 0
            ? TestColor.Error($"✗ {failed} failed")
            : TestColor.Subtle($"✗ {failed} failed");
        var skippedLabel = TestColor.Subtle($"⏭ {skipped} skipped");

        Console.WriteLine($"  Total: {results.Count}   {passedLabel}   {failedLabel}   {skippedLabel}");
        Console.WriteLine(TestColor.Subtle(Div));
        Console.WriteLine();
    }

    private static string FormatDuration(TimeSpan d)
    {
        if (d.TotalMilliseconds < 1) return "< 1ms";
        if (d.TotalSeconds < 1) return $"{(int)d.TotalMilliseconds}ms";
        return $"{d.TotalSeconds:F1}s";
    }
}
