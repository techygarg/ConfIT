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
}
