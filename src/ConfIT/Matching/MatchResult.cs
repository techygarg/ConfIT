namespace ConfIT.Matching;

public sealed record MatchResult(bool Passed, string? Description)
{
    private readonly IReadOnlyList<string>? _failures;

    public static MatchResult Ok { get; } = new(true, null);

    /// <summary>
    ///     The individual failures behind <see cref="Description" />, in report order. A failed result built from a
    ///     description alone has that description as its one failure; a passed result has none.
    /// </summary>
    public IReadOnlyList<string> Failures
    {
        get => _failures ?? (Passed || Description is null ? [] : [Description]);
        init => _failures = value;
    }

    // Equality stays what it was before Failures existed: a result is its verdict and its description, which already
    // holds every failure. Failures is a list, and a list would otherwise be compared by reference.
    public bool Equals(MatchResult? other) =>
        other is not null && Passed == other.Passed && Description == other.Description;

    public override int GetHashCode() => HashCode.Combine(Passed, Description);

    /// <summary>A failed result whose description is every failure, one after another.</summary>
    internal static MatchResult Failed(IReadOnlyList<string> failures) =>
        new(false, string.Join("\n\n", failures)) { Failures = failures };
}
