namespace ConfIT.Matching;

/// <summary>
///     Marks an exception as a mistake in the test that only a response can show, such as a <c>matcher.assert</c> path
///     that selects several values without <c>each</c>. It is raised while verifying, but no later response will cure it,
///     so a retried test does not send again for it. The exception keeps its own type and message; only the marker is
///     added, so what callers catch and what tests assert on is unchanged.
/// </summary>
internal static class DefinitionError
{
    private const string Key = "ConfIT.DefinitionError";

    /// <returns>The same exception, marked.</returns>
    internal static TException Mark<TException>(TException exception) where TException : Exception
    {
        exception.Data[Key] = true;
        return exception;
    }

    internal static bool IsMarked(Exception exception) => exception.Data.Contains(Key);
}
