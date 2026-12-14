namespace ConfIT;

/// <summary>
///     A test's response did not satisfy its definition. <see cref="Failures" /> lists everything that was wrong in
///     that one verification — the status code, each semantic matcher, each pattern and the body difference — so a
///     single run says it all. The exception derives from <see cref="Exception" /> on purpose: ConfIT references no
///     test framework, and every test framework reports any exception from a test as a failure.
/// </summary>
public sealed class ConfITAssertionException : Exception
{
    /// <param name="failures">One entry per failed check, in the order they are reported.</param>
    /// <exception cref="ArgumentException"><paramref name="failures" /> is null or empty</exception>
    public ConfITAssertionException(IReadOnlyList<string> failures)
        : base(Render(failures)) =>
        Failures = failures.ToArray();

    /// <summary>A retried test that used up its attempts: the last attempt's failures, led by the attempt count.</summary>
    internal ConfITAssertionException(IReadOnlyList<string> failures, int attempts, Exception lastAttempt)
        : base($"Failed after {attempts} attempts. The last attempt:\n\n{Render(failures)}", lastAttempt) =>
        Failures = failures.ToArray();

    public IReadOnlyList<string> Failures { get; }

    // One failure is the message on its own; several get a count and numbered entries.
    private static string Render(IReadOnlyList<string> failures)
    {
        if (failures is not { Count: > 0 })
            throw new ArgumentException("A verification failure needs at least one failure.", nameof(failures));

        return failures.Count == 1
            ? failures[0]
            : $"{failures.Count} verification failures:\n\n" +
              string.Join("\n\n", failures.Select((failure, index) => $"{index + 1}. {failure}"));
    }
}
