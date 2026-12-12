using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace ConfIT.Reader;

/// <summary>
///     The one way the library reads JSON text: a string stays a string. Newtonsoft's default turns any ISO-date-looking
///     string into a Date token, which then fails every text check (<c>startsWith</c>, <c>contains</c>, <c>matches</c>)
///     and prints in the machine's culture when it is put into a string. Test definitions, fixture files and response
///     bodies are all read here, so both sides of a comparison always agree on what a date is: text.
/// </summary>
internal static class JsonText
{
    internal static readonly JsonSerializerSettings Settings = new() { DateParseHandling = DateParseHandling.None };

    /// <exception cref="JsonReaderException">the text is not JSON, or has content after the JSON value</exception>
    internal static JToken Parse(string text)
    {
        using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
        var token = JToken.Load(reader);

        // JToken.Load stops after the first value, where JToken.Parse rejects anything that follows it.
        while (reader.Read())
            if (reader.TokenType != JsonToken.Comment)
                throw new JsonReaderException($"Additional text encountered after finished reading JSON content: {reader.Value ?? reader.TokenType.ToString()}");

        return token;
    }

    /// <exception cref="JsonReaderException">the text is not a JSON object</exception>
    internal static JObject ParseObject(string text) =>
        Parse(text) as JObject
        ?? throw new JsonReaderException("The JSON text is not an object.");

    internal static T Deserialize<T>(string json) => JsonConvert.DeserializeObject<T>(json, Settings)!;

    /// <summary>
    ///     A value as text that does not depend on the machine's culture: <c>1.5</c> is "1.5" everywhere, not "1,5".
    ///     Objects and arrays are their JSON.
    /// </summary>
    internal static string ToInvariantString(JToken token) =>
        token is JValue value ? value.ToString(null, CultureInfo.InvariantCulture) : token.ToString();
}
