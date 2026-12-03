using Newtonsoft.Json;

namespace ConfIT.Model;

/// <summary>
///     One <c>matcher.assert</c> entry: a JSONPath over the response document (<c>$.body</c>, <c>$.headers</c>,
///     <c>$.statusCode</c>) and the operators the selected value must satisfy. The operators are the entry's other
///     keys (<c>startsWith: /api/</c>, <c>gt: 18</c>, ...), so they are captured as extension data and validated
///     against the vocabulary before the request is sent.
/// </summary>
public class AssertRule
{
    public string Path { get; set; } = string.Empty;

    /// <summary>The path selects several values and every one must satisfy the operators.</summary>
    public bool Each { get; set; }

    [JsonExtensionData]
    public IDictionary<string, JToken> Operators { get; set; } = new Dictionary<string, JToken>();
}
