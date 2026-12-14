using System.Net.Http;
using ConfIT.Contract;

namespace ConfIT.Config.AuthProvider;

internal sealed class OAuth2ClientCredentialsProvider : IAuthTokenProvider
{
    private readonly string _accessToken;
    private readonly string _headerKey;

    internal OAuth2ClientCredentialsProvider(AuthConfig auth, HttpClient? httpClient = null)
    {
        _headerKey   = auth.HeaderKey ?? "Authorization";
        _accessToken = FetchToken(auth, httpClient);
    }

    public string HeaderKey() => _headerKey;
    public string Token()     => $"Bearer {_accessToken}";

    private static string FetchToken(AuthConfig auth, HttpClient? httpClient)
    {
        if (!Uri.TryCreate(auth.TokenUrl, UriKind.Absolute, out _))
            throw new InvalidOperationException(
                $"auth.tokenUrl '{auth.TokenUrl}' is not a valid absolute URL.");

        var ownsClient = httpClient is null;
        var client     = httpClient ?? new HttpClient();
        try
        {
            var response = PostToTokenEndpoint(client, auth);
            return ExtractAccessToken(response, auth.TokenUrl!);
        }
        finally
        {
            if (ownsClient) client.Dispose();
        }
    }

    private static HttpResponseMessage PostToTokenEndpoint(HttpClient client, AuthConfig auth)
    {
        var fields = new Dictionary<string, string>
        {
            ["grant_type"]    = "client_credentials",
            ["client_id"]     = auth.ClientId!,
            ["client_secret"] = auth.ClientSecret!,
        };
        if (!string.IsNullOrWhiteSpace(auth.Scope))
            fields["scope"] = auth.Scope;

        var response = client.PostAsync(auth.TokenUrl!, new FormUrlEncodedContent(fields))
                              .GetAwaiter().GetResult();

        // The endpoint's own error (`invalid_client`, `invalid_scope` and its description) says what to fix.
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"OAuth2 token request to '{auth.TokenUrl}' failed with " +
                $"{(int)response.StatusCode} {response.ReasonPhrase}: {Excerpt(ReadBody(response))}");

        return response;
    }

    private static string ExtractAccessToken(HttpResponseMessage response, string tokenUrl)
    {
        var body = ReadBody(response);
        JObject json;
        try
        {
            json = JObject.Parse(body);
        }
        catch (Newtonsoft.Json.JsonReaderException)
        {
            // A proxy or sign-in page answering 200 is the usual cause. The body is not quoted: an endpoint that
            // answers form-encoded (access_token=...) would put the token in the CI log.
            throw new InvalidOperationException(
                $"OAuth2 token response from '{tokenUrl}' is not JSON " +
                $"(Content-Type: {response.Content.Headers.ContentType?.ToString() ?? "none"}, {body.Length} characters)");
        }

        var token = json["access_token"]?.Value<string>();

        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException(
                $"OAuth2 token response from '{tokenUrl}' did not contain an 'access_token' field.");

        return token;
    }

    private static string ReadBody(HttpResponseMessage response) =>
        response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

    private static string Excerpt(string body)
    {
        var text = body.Trim();
        return text.Length <= 200 ? text : text[..200] + "…";
    }
}
