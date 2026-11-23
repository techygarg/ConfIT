using System.IO;
using System.Threading.Tasks;
using ConfIT.Config;
using ConfIT.Reader;
using ConfIT.Reporting;

namespace ConfIT;

/// <summary>
///     The suite's hook files and the two moments they run: setup right after the suite is built, teardown when it is
///     disposed. Files are loaded and validated by <see cref="Load"> before the bootstrapper starts anything, so a typo
///     never leaves a service running.
/// </summary>
internal sealed class SuiteHooks
{
    private readonly IReadOnlyList<(string Name, JToken Token)> _setup;
    private readonly IReadOnlyList<(string Name, JToken Token)> _teardown;
    private readonly string?                                    _setupFile;
    private readonly string?                                    _teardownFile;
    private TestSuiteContext?                                   _context;

    private SuiteHooks(
        IReadOnlyList<(string, JToken)> setup, string? setupFile,
        IReadOnlyList<(string, JToken)> teardown, string? teardownFile)
    {
        _setup        = setup;
        _setupFile    = setupFile;
        _teardown     = teardown;
        _teardownFile = teardownFile;
    }

    /// <returns>Null when no hook is configured.</returns>
    /// <exception cref="InvalidDataException">a configured file is missing or malformed; names the config key and the file</exception>
    internal static SuiteHooks? Load(HooksConfig? config)
    {
        if (config is null) return null;

        var setup    = HookFile.Load(config.Setup, "hooks.setup", asTeardown: false);
        var teardown = HookFile.Load(config.Teardown, "hooks.teardown", asTeardown: true);
        return setup.Count == 0 && teardown.Count == 0
            ? null
            : new SuiteHooks(setup, config.Setup, teardown, config.Teardown);
    }

    /// <summary>The context the steps run in: the suite's own, so their rows land in its summary.</summary>
    internal void Bind(TestSuiteContext context) => _context = context;

    /// <exception cref="InvalidOperationException">a step failed; names hooks.setup, the file and the step</exception>
    internal void RunSetup()
    {
        if (_setup.Count == 0) return;

        var failures = Run(_setup, _setupFile!, stopAtFirstFailure: true);
        if (failures.Count > 0)
            throw new InvalidOperationException(
                $"hooks.setup step '{failures[0].Step}' in '{_setupFile}' failed: {failures[0].Failure.Message}",
                failures[0].Failure);
    }

    /// <summary>Runs every step. A failing step is recorded as a failed row and printed; nothing is thrown.</summary>
    internal void RunTeardown()
    {
        if (_teardown.Count == 0) return;

        foreach (var (step, failure) in Run(_teardown, _teardownFile!, stopAtFirstFailure: false))
            Console.WriteLine($"{TestColor.Error($"  hooks.teardown step '{step}' failed:")} {failure.Message}");
    }

    // A fixture constructor runs under xUnit's synchronization context: awaiting a continuation that wants to resume
    // on it while the constructor blocks would deadlock. A thread-pool thread has no such context.
    private IReadOnlyList<(string Step, Exception Failure)> Run(
        IReadOnlyList<(string Name, JToken Token)> steps, string file, bool stopAtFirstFailure) =>
        Task.Run(async () =>
        {
            using var runner = new SuiteHookRunner(_context!);
            return await runner.RunAsync(steps, file, stopAtFirstFailure);
        }).GetAwaiter().GetResult();
}
