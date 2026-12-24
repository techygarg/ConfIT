using System.Runtime.CompilerServices;

namespace ConfIT.UnitTest;

public class PublicApiTests
{
    // Read from the source tree, where the file is edited, and named in the failure for the same reason.
    private static string ApprovedFile([CallerFilePath] string testFile = "") =>
        Path.Combine(Path.GetDirectoryName(testFile)!, "PublicApi.approved.txt");

    /// <summary>
    ///     Everything a consumer can name or override in ConfIT.dll: public types, and their public and protected members
    ///     with static, virtual, abstract and sealed. Reflection does not see nullability (<c>string</c> and
    ///     <c>string?</c> read the same), so that stays outside this test. One file serves both target frameworks.
    /// </summary>
    [Fact]
    public void PublicApi_ComparedWithApprovedFile_HasNoDifference()
    {
        // Given
        var approvedFile = ApprovedFile();
        var approved     = File.ReadAllLines(approvedFile);

        // When
        var actual = PublicApiDescriber.Describe(typeof(BaseTest).Assembly);

        // Then
        var removed = approved.Except(actual).ToList();
        var added   = actual.Except(approved).ToList();
        if (removed.Count + added.Count > 0)
            Assert.Fail(
                "The public and protected API of ConfIT changed.\n" +
                $"Removed (in the approved file, no longer in the library):\n{Lines(removed)}\n" +
                $"Added (in the library, not in the approved file):\n{Lines(added)}\n" +
                $"If the change is intended, edit {approvedFile} to match.");
    }

    private static string Lines(IReadOnlyCollection<string> lines) =>
        lines.Count == 0 ? "  (none)" : string.Join("\n", lines.Select(line => "  " + line));
}
