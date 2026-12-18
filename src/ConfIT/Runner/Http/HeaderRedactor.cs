namespace ConfIT.Runner.Http;

/// <summary>
///     Decides which header values are secret and replaces them with <see cref="Mask" />. Every header a failure
///     report prints goes through it as it is recorded, so a secret is never held where an output path could print
///     it. Names compare without regard to case; a masked value is replaced completely.
/// </summary>
internal sealed class HeaderRedactor
{
    internal const string Mask = "***";

    private static readonly string[] AlwaysSecret = { "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie" };

    private readonly HashSet<string> _secret = new(AlwaysSecret, StringComparer.OrdinalIgnoreCase);

    /// <param name="configured">The suite's <c>redactHeaders</c>.</param>
    /// <param name="authHeaderName">The header the configured auth provider sets, such as <c>X-Api-Key</c>.</param>
    internal HeaderRedactor(IEnumerable<string>? configured, string? authHeaderName)
    {
        foreach (var name in (configured ?? Enumerable.Empty<string>()).Append(authHeaderName))
            if (!string.IsNullOrWhiteSpace(name))
                _secret.Add(name.Trim());
    }

    internal bool IsSecret(string headerName) => _secret.Contains(headerName);

    internal string Redact(string headerName, string value) => IsSecret(headerName) ? Mask : value;
}
