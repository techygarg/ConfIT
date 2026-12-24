namespace ConfIT.Reporting;

public sealed class TestResultCollector : IDisposable
{
    private readonly object _lock = new();

    private readonly List<TestResult> _results = new();
    private bool _summaryPrinted;

    public void Dispose()
    {
        PrintSummary();
    }

    public void Record(string name, TestRunStatus status, TimeSpan? duration = null, string? sourceFile = null, string? reason = null)
    {
        lock (_lock)
        {
            _results.Add(new TestResult(name, status, duration, sourceFile, reason));
        }
    }

    private void PrintSummary()
    {
        if (_results.Count == 0 || _summaryPrinted) return;
        _summaryPrinted = true;

        SuiteSummary.Print(_results, Console.Out);   // read now, so a redirected Console.Out is the one written to
    }
}
