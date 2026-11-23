using System.IO;
using Newtonsoft.Json;

namespace ConfIT.Reader;

/// <summary>
///     Loads a suite hook file: DSL steps, written like tests (<c>name: { api: ... }</c>) in definition order. A hook file
///     lives outside the folder <see cref="TestReader" /> scans, so it is never also run as ordinary tests; its path is
///     relative to the test output folder, like the <c>folders</c> entries. Any problem is an error that names the
///     config key and the file, raised before the suite starts anything.
/// </summary>
internal static class HookFile
{
    /// <param name="path">The configured path, or null when the hook is not configured.</param>
    /// <param name="configKey">For messages, for example <c>hooks.setup</c>.</param>
    /// <param name="asTeardown">Steps are marked as teardown steps: skipped, not failed, when a variable they use is undefined.</param>
    /// <exception cref="InvalidDataException">the file is missing or unreadable, or a step is malformed</exception>
    internal static IReadOnlyList<(string Name, JToken Token)> Load(string? path, string configKey, bool asTeardown)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Array.Empty<(string, JToken)>();

        var fullPath = Path.GetFullPath(path, Environment.CurrentDirectory);
        if (!File.Exists(fullPath))
            throw new InvalidDataException($"'{configKey}' names '{path}', which does not exist (looked in {fullPath})");

        var steps = Read(fullPath, path, configKey);
        foreach (var (name, token) in steps)
        {
            if (token is not JObject step || !step.ContainsKey("api"))
                throw new InvalidDataException(
                    $"'{configKey}' file '{path}': step '{name}' needs an 'api' block, like a test");

            if (asTeardown)
                step["$teardown"] = true;
        }

        DependencyValidator.Validate(steps, fullPath);
        MatcherSettingsValidator.Validate(steps, fullPath);
        return steps;
    }

    private static List<(string Name, JToken Token)> Read(string fullPath, string path, string configKey)
    {
        try
        {
            return TestReader.ParseFile(fullPath).Properties().Select(p => (p.Name, p.Value)).ToList();
        }
        catch (JsonReaderException exception)
        {
            throw new InvalidDataException($"'{configKey}' file '{path}' is not valid JSON: {exception.Message}", exception);
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"'{configKey}' file '{path}': {exception.Message}", exception);
        }
    }
}
