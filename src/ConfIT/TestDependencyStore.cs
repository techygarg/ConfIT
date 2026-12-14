using System.Collections.Concurrent;

namespace ConfIT;

public sealed class TestDependencyStore
{
    public static readonly TestDependencyStore Instance = new();

    private readonly ConcurrentDictionary<string, TestRunStatus> _status = new();

    public void RecordStatus(string testName, TestRunStatus status)
        => _status[testName] = status;

    /// <summary>True when at least one of the named tests passed or failed; a skipped or unrecorded test did not run.</summary>
    internal bool HasRun(IEnumerable<string> testNames) =>
        testNames.Any(name => _status.TryGetValue(name, out var status) && status is TestRunStatus.Passed or TestRunStatus.Failed);

    public (string Name, TestRunStatus Status)? CheckPrerequisites(List<string>? depends)
    {
        if (depends is not { Count: > 0 }) return null;

        foreach (var dep in depends)
        {
            if (!_status.TryGetValue(dep, out var status))
                throw new InvalidOperationException(
                    $"Prerequisite '{dep}' has not run in this process: a single test run on its own, a test runner's " +
                    "filter, or a prerequisite in another file leaves it without a result. Run the whole file, or " +
                    "select tests with the suite's tag or name filter, which records skipped tests.");

            if (status != TestRunStatus.Passed)
                return (dep, status);
        }

        return null;
    }
}
