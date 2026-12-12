using System.IO;
using System.Threading.Tasks;
using ConfIT.Config;
using ConfIT.Reader;
using ConfIT.Reporting;

namespace ConfIT;

/// <summary>
///     The suite's hook files and the two moments they run: setup right after the suite is built, teardown when it is
///     disposed. Files are loaded and validated by <see cref="Load" /> before the bootstrapper starts anything, so a typo
///     never leaves a service running.
/// </summary>
internal sealed class SuiteHooks
{
    private readonly HookSteps? _setup;
    private readonly HookSteps? _teardown;

    private SuiteHooks(HookSteps? setup, HookSteps? teardown)
    {
        _setup    = setup;
        _teardown = teardown;
    }

    /// <returns>Null when no hook is configured.</returns>
    /// <exception cref="InvalidDataException">a configured file is missing or malformed; names the config key and the file</exception>
    internal static SuiteHooks? Load(HooksConfig? config)
    {
        if (config is null) return null;

        var setup    = HookSteps.Load(config.Setup, "hooks.setup", asTeardown: false);
        var teardown = HookSteps.Load(config.Teardown, "hooks.teardown", asTeardown: true);
        return setup is null && teardown is null ? null : new SuiteHooks(setup, teardown);
    }

    /// <param name="context">The suite's own context, so the steps' rows land in its summary.</param>
    /// <exception cref="InvalidOperationException">a step failed; names hooks.setup, the file and the step</exception>
    internal void RunSetup(TestSuiteContext context)
    {
        if (_setup is null) return;

        var failures = Run(_setup, context, stopAtFirstFailure: true);
        if (failures.Count > 0)
            throw new InvalidOperationException(
                $"hooks.setup step '{failures[0].Step}' in '{_setup.File}' failed: {failures[0].Failure.Message}",
                failures[0].Failure);
    }

    /// <summary>Runs every step. A failing step is recorded as a failed row and printed; nothing is thrown.</summary>
    internal void RunTeardown(TestSuiteContext context)
    {
        if (_teardown is null) return;

        foreach (var (step, failure) in Run(_teardown, context, stopAtFirstFailure: false))
            Console.WriteLine($"{TestColor.Error($"  hooks.teardown step '{step}' failed:")} {failure.Message}");
    }

    // A fixture constructor runs under xUnit's synchronization context: awaiting a continuation that wants to resume
    // on it while the constructor blocks would deadlock. A thread-pool thread has no such context.
    private static IReadOnlyList<(string Step, Exception Failure)> Run(
        HookSteps hook, TestSuiteContext context, bool stopAtFirstFailure) =>
        Task.Run(async () =>
        {
            using var runner = new SuiteHookRunner(context);
            return await runner.RunAsync(hook.Steps, hook.File, stopAtFirstFailure);
        }).GetAwaiter().GetResult();

    // One configured hook file and its steps; a hook that is not configured, or has no steps, is null.
    private sealed record HookSteps(string File, IReadOnlyList<(string Name, JToken Token)> Steps)
    {
        internal static HookSteps? Load(string? file, string configKey, bool asTeardown)
        {
            var steps = HookFile.Load(file, configKey, asTeardown);
            return file is null || steps.Count == 0 ? null : new HookSteps(file, steps);
        }
    }
}
