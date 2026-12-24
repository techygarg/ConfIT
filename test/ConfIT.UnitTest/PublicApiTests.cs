using System.Runtime.CompilerServices;

namespace ConfIT.UnitTest;

public class PublicApiTests
{
    // Read from the source tree, where the file is edited, and named in the failure for the same reason.
    private static string ApprovedFile([CallerFilePath] string testFile = "") =>
        Path.Combine(Path.GetDirectoryName(testFile)!, "PublicApi.approved.txt");

    /// <summary>
    ///     Everything a consumer can name or override in ConfIT.dll: public types (static, sealed, abstract), and their
    ///     public and protected members (static, virtual, abstract). Reflection does not see nullability (<c>string</c> and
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
        var (removed, added) = PublicApiDescriber.Difference(approved, actual);
        if (removed.Count + added.Count > 0)
            Assert.Fail(
                "The public and protected API of ConfIT changed.\n" +
                $"Removed (in the approved file, no longer in the library):\n{Lines(removed)}\n" +
                $"Added (in the library, not in the approved file):\n{Lines(added)}\n" +
                $"If the change is intended, edit {approvedFile} to match.");
    }

    [Fact]
    public void Difference_ApprovedTextWithoutTheSecondHooksLine_NamesTheTypeThatLostIt()
    {
        // Given — `Hooks` stands under two types in the approved text
        var approved = File.ReadAllLines(ApprovedFile()).ToList();
        var actual   = approved.ToList();
        var second   = approved.FindLastIndex(line => line.Contains(" Hooks { get; set; }"));
        actual.RemoveAt(second);

        // When
        var (removed, added) = PublicApiDescriber.Difference(approved, actual);

        // Then
        added.Should().BeEmpty();
        removed.Should().ContainSingle().Which.Should().StartWith("sealed class ConfIT.Config.").And.Contain("Hooks { get; set; }");
    }

    [Fact]
    public void Difference_ApprovedTextWithoutOneOfSeveralCtorLines_NamesTheTypeThatLostIt()
    {
        // Given — `public ctor()` stands under many types
        var approved = File.ReadAllLines(ApprovedFile()).ToList();
        var actual   = approved.ToList();
        var third    = Enumerable.Range(0, actual.Count).Where(index => actual[index] == "  public ctor()").ElementAt(2);
        actual.RemoveAt(third);

        // When
        var (removed, added) = PublicApiDescriber.Difference(approved, actual);

        // Then
        added.Should().BeEmpty();
        removed.Should().ContainSingle().Which.Should().Contain("class ConfIT.").And.EndWith("public ctor()");
    }

    private static string Lines(IReadOnlyCollection<string> lines) =>
        lines.Count == 0 ? "  (none)" : string.Join("\n", lines.Select(line => "  " + line));
}
