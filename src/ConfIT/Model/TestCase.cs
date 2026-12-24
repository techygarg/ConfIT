using Newtonsoft.Json;

namespace ConfIT.Model;

public class TestCase
{
    public List<string>? Depends { get; set; }
    public List<string>? Tags { get; set; }

    /// <summary>Named values declared once per test, in order; a JObject keeps the declaration order.</summary>
    public JObject? Vars { get; set; }

    /// <summary>
    ///     Set by <c>TestReader</c> on the steps of a file's <c>teardown:</c> block, never written in a test file: the
    ///     step runs after the file's tests whatever the filter says, and is skipped, not failed, when the data it
    ///     cleans up was never created.
    /// </summary>
    [JsonProperty("$teardown")]    // the literal stays here: tools read it from this attribute; TeardownKey is the same name
    public bool Teardown { get; set; }

    /// <summary>The test names of the step's file; the step runs only when at least one of them passed or failed.</summary>
    [JsonProperty("$teardownFor")]
    public List<string>? TeardownFor { get; set; }

    /// <summary>The key a teardown step carries in a test definition, for <see cref="Teardown" />.</summary>
    internal const string TeardownKey = "$teardown";

    /// <summary>The key a teardown step carries in a test definition, for <see cref="TeardownFor" />.</summary>
    internal const string TeardownForKey = "$teardownFor";

    public TestMock? Mock { get; set; }
    // Required in a test file: a test without an `api` block fails when it is read, naming the test.
    public TestApi Api { get; set; } = null!;
}
