using ConfIT.Reporting;

namespace ConfIT.Matching;

/// <summary>
///     The look of a failure that sets what was expected against what arrived: a title, then each field (or the whole
///     body) as an "expected:" and an "actual:" line, with a sentinel such as <c>&lt;missing&gt;</c> where a side has no
///     value and a hint where the author needs a nudge. Every such failure is built here, so they read the same;
///     <see cref="TestColor" /> chooses how each part is coloured.
/// </summary>
internal static class MismatchText
{
    private const string BodyTitle = "Response body mismatch:";

    /// <summary>A body mismatch: the title, then <paramref name="detail" /> after a blank line.</summary>
    internal static string Body(string detail) => Titled(BodyTitle, detail);

    internal static string Titled(string title, string detail) => $"{TestColor.Error(title)}\n\n{detail}";

    /// <summary>The two indented lines that set the expected value beside the actual one.</summary>
    internal static string ExpectedActual(string expected, string actual) =>
        $"  {TestColor.Expected("expected:")} {expected}\n  {TestColor.Actual("actual:")}   {actual}";

    /// <summary>One differing field: its emphasised path, then what was expected and what arrived.</summary>
    internal static string Field(string path, string expected, string actual) =>
        $"{TestColor.Emphasis(path)}\n{ExpectedActual(expected, actual)}";

    /// <summary>A stand-in for a value that is not there, such as <c>&lt;missing&gt;</c>.</summary>
    internal static string Sentinel(string text) => TestColor.Subtle(text);

    internal static string Hint(string text) => $"  {TestColor.Subtle(text)}";
}
