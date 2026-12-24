using System.Threading.Tasks;
using ConfIT.Reporting;

namespace ConfIT;

/// <summary>
///     Runs a hook file's steps through the real test pipeline: the suite's HTTP client, config and result collector,
///     but no filter, so every step runs and appears in the summary. Create it, run the steps and dispose it straight
///     away, which also frees a mock server's port before any test class starts its own.
/// </summary>
internal sealed class SuiteHookRunner : IDisposable
{
    private readonly TestPipeline _pipeline;

    internal SuiteHookRunner(TestSuiteContext context)
    {
        _pipeline = new TestPipeline(context with { Filter = null }, logger: null, new TestConsole(() => null));
    }

    public void Dispose() => _pipeline.Dispose();

    /// <returns>The steps that failed, in order; with <paramref name="stopAtFirstFailure" /> at most one.</returns>
    internal async Task<IReadOnlyList<(string Step, Exception Failure)>> RunAsync(
        IReadOnlyList<(string Name, JToken Token)> steps, string sourceFile, bool stopAtFirstFailure)
    {
        var failures = new List<(string, Exception)>();
        foreach (var (name, token) in steps)
        {
            try
            {
                var step = _pipeline.Read(name, token, sourceFile);
                await _pipeline.Run(name, step, sourceFile);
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
