using ConfIT.Contract;

namespace ConfIT.Config.AuthProvider;

/// <summary>
///     The auth types a suite config may name: for each, its name, the fields it must set and how its provider is built
///     live only here. The config check and the provider factory read this one table. A new type still needs its
///     provider class, and any <see cref="AuthConfig" /> field it reads.
/// </summary>
internal static class AuthProviders
{
    // The order of the entries is the order the "must be one of" message lists them; an entry's required fields are
    // checked in the order written.
    private static readonly Kind[] Kinds =
    [
        new("bearer",
            [("token", auth => auth.Token)],
            auth => new BearerAuthTokenProvider(auth.Token!, auth.HeaderKey)),
        new("oauth2-client-credentials",
            [("tokenUrl", auth => auth.TokenUrl), ("clientId", auth => auth.ClientId), ("clientSecret", auth => auth.ClientSecret)],
            auth => new OAuth2ClientCredentialsProvider(auth)),
        new("api-key",
            [("headerKey", auth => auth.HeaderKey), ("value", auth => auth.Value)],
            auth => new ApiKeyAuthTokenProvider(auth.HeaderKey!, auth.Value!))
    ];

    /// <summary>Checks that the auth type is known and that the fields it needs are set; nothing to check without an auth block.</summary>
    internal static void Validate(AuthConfig? auth, string section, string filePath)
    {
        if (auth is null) return;
        Config.Validate.OneOf(auth.Type, $"{section}.auth.type", filePath, Kinds.Select(kind => kind.Type).ToArray());

        foreach (var (key, read) in KindOf(auth.Type).Required)
            Config.Validate.Required(read(auth), $"{section}.auth.{key}", filePath);
    }

    /// <exception cref="InvalidOperationException">the type is not one of the known ones, or not set</exception>
    internal static IAuthTokenProvider Create(AuthConfig auth) => KindOf(auth.Type).Create(auth);

    private static Kind KindOf(string? type) =>
        Kinds.FirstOrDefault(kind => kind.Type == type)
        ?? throw new InvalidOperationException($"Unknown auth type '{type}'.");

    private sealed record Kind(
        string Type,
        (string Key, Func<AuthConfig, string?> Read)[] Required,
        Func<AuthConfig, IAuthTokenProvider> Create);
}
