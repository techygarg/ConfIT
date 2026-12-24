using System.Threading.Tasks;
using WireMock.Logging;

namespace ConfIT.Runner.Mock;

/// <summary>
///     Decides when the mock server's log can be trusted, and so when the calls the service made during a test are
///     judged against its <c>verify</c> blocks and, for a strict mock, against the stubs it declared (the rules are
///     <see cref="CallChecker" />'s). Run once, after the last attempt, so every attempt's calls are counted. A call is
///     logged by the server just after its response is written, so the log can be a moment behind the test's response:
///     a failure is re-read for a moment before it is believed, and a pass on a check a late call could break
///     (<c>count</c>, <c>max</c>, <c>mock.strict</c>) waits until the log has been quiet for a while. A test whose
///     checks only a missing call can fail pays no wait when they pass.
/// </summary>
internal sealed class MockCallVerifier
{
    private static readonly TimeSpan LogPollInterval = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan LogQuietWindow  = TimeSpan.FromMilliseconds(100);

    private readonly Func<IEnumerable<ILogEntry>> _log;
    private readonly IReadOnlyList<MockStub> _stubs;
    private readonly bool _strict;

    /// <param name="log">Reads the server's log; asked again at every poll, since the log keeps growing.</param>
    /// <param name="stubs">The stubs the test registered, in declaration order.</param>
    /// <param name="strict">Whether a call no stub matched is a failure (<c>mock.strict</c>).</param>
    internal MockCallVerifier(Func<IEnumerable<ILogEntry>> log, IReadOnlyList<MockStub> stubs, bool strict)
    {
        _log    = log;
        _stubs  = stubs;
        _strict = strict;
    }

    /// <param name="settle">How long a failure may be re-read, and a passing upper bound waited for, before it stands.</param>
    /// <returns>The failures, in the order the stubs are declared, then the unmatched requests; empty when all is well.</returns>
    internal async Task<IReadOnlyList<string>> VerifyAsync(TimeSpan settle)
    {
        var deadline = DateTime.UtcNow + settle;
        var failures = Check();
        while (failures.Count > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(LogPollInterval);
            failures = Check();
        }

        if (failures.Count > 0 || !HasUpperBound()) return failures;

        await WaitForQuietLog(deadline);
        return Check();
    }

    // A check that more calls could still fail: an exact or maximum count, or a strict mock (any unmatched call).
    private bool HasUpperBound() =>
        _strict || _stubs.Any(stub => stub.Verify is { Count: not null } or { Max: not null });

    // Waits until no call has been logged for the quiet window, or the deadline passes.
    private async Task WaitForQuietLog(DateTime deadline)
    {
        var count      = _log().Count();
        var quietSince = DateTime.UtcNow;
        while (DateTime.UtcNow - quietSince < LogQuietWindow && DateTime.UtcNow < deadline)
        {
            await Task.Delay(LogPollInterval);
            var now = _log().Count();
            if (now == count) continue;

            count      = now;
            quietSince = DateTime.UtcNow;
        }
    }

    private IReadOnlyList<string> Check()
    {
        var entries  = _log();
        var failures = new List<string>();

        foreach (var stub in _stubs.Where(stub => stub.Verify is not null))
        {
            var actual  = entries.Count(entry => entry.MappingGuid == stub.Id && CallChecker.IsCounted(stub.Verify!, entry));
            var failure = CallChecker.CountFailure(stub, actual);
            if (failure is not null) failures.Add(failure);
        }

        if (_strict)
            failures.AddRange(CallChecker.UnmatchedFailures(entries.Where(entry => entry.MappingGuid is null), _stubs));

        return failures;
    }
}
