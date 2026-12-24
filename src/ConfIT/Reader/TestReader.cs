using System.IO;
using ConfIT.Model;
using Newtonsoft.Json;
using YamlDotNet.Core;

namespace ConfIT.Reader;

public static class TestReader
{
    public static IEnumerable<object[]> GetTestsForAFile(string testFolderName, string fileName)
    {
        var filePath = Path.GetFullPath($"{testFolderName}/{fileName}");
        return GetTestsFromParsedFile(filePath);
    }

    public static IEnumerable<object[]> GetTestsForAFolder(string testFolderName)
    {
        // Sort alphabetically — Directory.GetFiles returns inode order on Linux,
        // which is non-deterministic. Tests that depend on prior state (e.g. create
        // then retrieve) must run in consistent file order across all platforms.
        var files = Directory.GetFiles(Path.GetFullPath(testFolderName))
            .Where(f => Path.GetExtension(f).Equals(".json", StringComparison.OrdinalIgnoreCase)
                        || IsYaml(f))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

        return files.SelectMany(GetTestsFromParsedFile);
    }

    internal const string TeardownKey = "teardown";

    private static IEnumerable<object[]> GetTestsFromParsedFile(string filePath)
    {
        var fileContent = ParseFile(filePath);
        var fileName    = Path.GetFileName(filePath);

        var tests = fileContent.Properties()
            .Where(p => p.Name != TeardownKey)
            .Select(p => (Name: p.Name, Token: p.Value))
            .ToList();
        // The markers TestReader puts on teardown steps are not for a test to set: one would skip its filter.
        foreach (var (name, token) in tests)
            if (token is JObject test && (test.ContainsKey(TestCase.TeardownKey) || test.ContainsKey(TestCase.TeardownForKey)))
                throw new InvalidDataException(
                    $"Test '{name}' in '{filePath}' sets $teardown or $teardownFor, which mark teardown steps; " +
                    "put cleanup steps under the file's 'teardown:' key instead.");

        var steps = TeardownSteps(fileContent, filePath, tests.Select(test => test.Name).ToList());

        // Steps follow the tests, so a step may depend on a test or on an earlier step but never on a later one.
        var everything = tests.Concat(steps).ToList();
        ValidateSteps(everything, filePath);

        foreach (var (name, token) in everything)
            yield return [name, token, fileName];
    }

    // `teardown` is a reserved top-level key holding the file's cleanup steps (name -> step, the same DSL as a test).
    // The steps become ordinary rows after the file's tests; the markers tell TestPipeline to run them whatever the
    // filter says, and only when one of the file's tests ran.
    private static List<(string Name, JToken Token)> TeardownSteps(JObject fileContent, string filePath, List<string> testNames)
    {
        if (!fileContent.TryGetValue(TeardownKey, out var block))
            return new List<(string, JToken)>();

        if (block is not JObject steps || steps.ContainsKey("api"))
            throw new InvalidDataException(
                $"'{TeardownKey}' is a reserved key in '{filePath}': it holds the file's teardown steps " +
                "(step name -> step). A test cannot be named 'teardown'; rename it.");

        var marked = new List<(string, JToken)>();
        foreach (var step in steps.Properties())
        {
            if (step.Value is not JObject token || !token.ContainsKey("api"))
                throw new InvalidDataException(
                    $"Teardown step '{step.Name}' in '{filePath}' needs an 'api' block, like a test.");

            // A step and a test share one namespace: results, `depends` and the dependency store are keyed by name.
            if (testNames.Contains(step.Name))
                throw new InvalidDataException(
                    $"Teardown step '{step.Name}' in '{filePath}' has the same name as a test in that file; " +
                    "rename the step.");

            token[TestCase.TeardownKey]    = true;
            token[TestCase.TeardownForKey] = new JArray(testNames);
            marked.Add((step.Name, token));
        }

        return marked;
    }

    /// <summary>The checks every list of runnable steps gets, from a test file or a hook file: depends and matcher settings.</summary>
    internal static void ValidateSteps(IReadOnlyList<(string Name, JToken Token)> steps, string filePath)
    {
        DependencyValidator.Validate(steps, filePath);
        MatcherSettingsValidator.Validate(steps, filePath);
    }

    internal static JObject ParseFile(string filePath)
    {
        var content = File.ReadAllText(filePath);
        if (IsYaml(filePath)) return LoadYaml(content, filePath);

        try
        {
            return JsonText.ParseObject(content);
        }
        catch (JsonReaderException ex)
        {
            throw new JsonReaderException($"JSON parse error in '{filePath}': {ex.Message}", ex);
        }
    }

    private static JObject LoadYaml(string content, string filePath)
    {
        try
        {
            return YamlConverter.ToJObject(content);
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException($"YAML parse error in '{filePath}': {ex.Message}", ex);
        }
        catch (JsonReaderException ex)
        {
            // An empty file, one holding only comments, or one whose top level is a list or a value, not tests.
            throw new InvalidDataException(
                $"'{filePath}' is not a mapping of names to tests or steps (it is empty, only comments, a list or a value): {ex.Message}", ex);
        }
    }

    private static bool IsYaml(string path)
    {
        return Path.GetExtension(path).Equals(".yaml", StringComparison.OrdinalIgnoreCase) ||
               Path.GetExtension(path).Equals(".yml", StringComparison.OrdinalIgnoreCase);
    }
}
