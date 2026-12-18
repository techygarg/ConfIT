using System.Threading.Tasks;

namespace ConfIT;

/// <summary>
///     Runs a hook file's steps through the real test pipeline: the suite's HTTP client, config and result collector,
///     but no filter, so every step runs and appears in the summary. It is a <see cref="BaseTest" /> because that is
///     the pipeline; create it, run the steps and dispose it straight away, which also frees a mock server's port
///     before any test class starts its own.
/// </summary>
internal sealed class SuiteHookRunner : BaseTest
{
    internal SuiteHookRunner(TestSuiteContext context) : base(context with { Filter = null })
    {
    }

    /// <returns>The steps that failed, in order; with <paramref name="stopAtFirstFailure" /> at most one.</returns>
    internal async Task<IReadOnlyList<(string Step, Exception Failure)>> RunAsync(
        IReadOnlyList<(string Name, JToken Token)> steps, string sourceFile, bool stopAtFirstFailure)
    {
        var failures = new List<(string, Exception)>();
        foreach (var (name, token) in steps)
        {
            try
            {
                await Execute(name, token, sourceFile);
            }
            catch (Exception exception)
            {
                failures.Add((name, exception));
                if (stopAtFirstFailure) break;
            }
        }

        return failures;
    }
}
