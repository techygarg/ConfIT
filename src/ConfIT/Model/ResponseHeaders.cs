using System.Net.Http;

namespace ConfIT.Model;

/// <summary>
///     The headers of a response, response and content headers together (<c>Content-Type</c> is a content header in
///     .NET), looked up by name without regard to case. Every value is kept, in the order received.
/// </summary>
internal sealed class ResponseHeaders
{
    private readonly Dictionary<string, string[]> _values;

    private ResponseHeaders(Dictionary<string, string[]> values) => _values = values;

    internal static ResponseHeaders Empty { get; } = new(new Dictionary<string, string[]>());

    internal static ResponseHeaders From(HttpResponseMessage response)
    {
        var values = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var header in response.Headers)
            values[header.Key] = header.Value.ToArray();

        if (response.Content is not null)
            foreach (var header in response.Content.Headers)
                values[header.Key] = header.Value.ToArray();

        return new ResponseHeaders(values);
    }

    /// <summary>The headers as the response document holds them: lower-cased names, the first value of each.</summary>
    internal JObject ToDocument()
    {
        var headers = new JObject();
        foreach (var (name, values) in _values)
            headers[name.ToLowerInvariant()] = values.FirstOrDefault();

        return headers;
    }

    /// <summary>The header's values joined with <c>", "</c>, or false when the response does not carry it.</summary>
    internal bool TryGetJoined(string name, out string value)
    {
        if (_values.TryGetValue(name, out var parts))
        {
            value = string.Join(", ", parts);
            return true;
        }

        value = string.Empty;
        return false;
    }
}
