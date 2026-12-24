using ConfIT.Model;
using static System.Environment;

namespace ConfIT;

public class TestFilter
{
    // " smoke , user " is two tags; "" or " , " (a CI input left empty) is none, so nothing is filtered out.
    private const StringSplitOptions Entries = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;

    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<string> TestNames { get; init; } = [];

    public static TestFilter CreateForTags(string tags) => new()
    {
        Tags = tags?.Split(',', Entries).ToList() ?? []
    };

    public static TestFilter CreateForTagsFromEnvVariable(string tagKey) => new()
    {
        Tags = string.IsNullOrWhiteSpace(tagKey)
            ? []
            : GetEnvironmentVariable(tagKey)?.Split(',', Entries).ToList() ?? []
    };

    public static TestFilter CreateForTests(string testNames) => new()
    {
        TestNames = testNames?.Split(',', Entries).ToList() ?? []
    };

    public static TestFilter CreateForTestsFromEnvVariable(string testNamesKey) => new()
    {
        TestNames = string.IsNullOrWhiteSpace(testNamesKey)
            ? []
            : GetEnvironmentVariable(testNamesKey)?.Split(',', Entries).ToList() ?? []
    };

    /// <summary>
    ///     Whether a test is left out of this run: its name is not among <see cref="TestNames" />, or it shares no tag
    ///     with <see cref="Tags" />. A list that is empty filters nothing; names and tags ignore case and surrounding spaces.
    /// </summary>
    internal bool Excludes(string testName, TestCase testCase)
    {
        if (TestNames.Count > 0
            && !TestNames.Any(n =>
                n.Trim().Equals(testName.Trim(), StringComparison.InvariantCultureIgnoreCase)))
            return true;

        if (Tags.Count > 0)
            if (testCase.Tags is not { Count: > 0 }
                || !testCase.Tags.Select(s => s.Trim())
                    .Intersect(Tags.Select(s => s.Trim()), StringComparer.InvariantCultureIgnoreCase)
                    .Any())
                return true;

        return false;
    }
}
