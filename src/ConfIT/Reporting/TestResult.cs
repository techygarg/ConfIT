namespace ConfIT.Reporting;

/// <summary>What one test came to: its outcome, how long it took, the file it was defined in and, for a skip, why.</summary>
internal sealed record TestResult(string Name, TestRunStatus Status, TimeSpan? Duration, string? SourceFile, string? Reason);
