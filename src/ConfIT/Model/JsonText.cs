using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace ConfIT.Model;

/// <summary>
///     The one way the library reads JSON text: a string stays a string. Newtonsoft's default turns any ISO-date-looking
///     string into a Date token, which then fails every text check (<c>startsWith</c>, <c>contains</c>, <c>matches</c>)
///     and prints in the machine's culture when it is put into a string. Test definitions, fixture files and response
///     bodies are all read here, so both sides of a comparison always agree on what a date is: text.
/// </summary>
internal static class JsonText
{
    internal static readonly JsonSerializerSettings Settings = new()
    {
        DateParseHandling = DateParseHandling.None,
        Converters        = { new TextValueConverter() }
    };

    /// <summary>Reads a test definition (or a JSON round trip of one) into its model with <see cref="Settings" />.</summary>
    internal static T ToObject<T>(JToken token) => token.ToObject<T>(JsonSerializer.Create(Settings))!;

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
    ///     A copy of a test definition that shares nothing with the original, so a stage can change it freely; it goes
    ///     through the same reading as everything else, so a date-looking string stays text.
    /// </summary>
    internal static T Copy<T>(T value) => Deserialize<T>(JsonConvert.SerializeObject(value));

    /// <summary>
    ///     A value as text, as a test file writes it, whatever the machine's culture: <c>1.5</c> is "1.5" everywhere, not
    ///     "1,5", and a boolean is "true" or "false", not .NET's "True". Objects and arrays are their JSON.
    /// </summary>
    internal static string ToInvariantString(JToken token) => token switch
    {
        JValue { Type: JTokenType.Boolean } flag => flag.Value<bool>() ? "true" : "false",
        JValue value                             => value.ToString(null, CultureInfo.InvariantCulture),
        _                                        => token.ToString()
    };

    /// <summary>The key a conversion failed at, from either exception Json.NET throws for a value of the wrong type.</summary>
    internal static string? KeyOf(JsonException exception) => exception switch
    {
        JsonSerializationException serialization => serialization.Path,
        JsonReaderException reader               => reader.Path,
        _                                        => null
    };

    /// <summary>
    ///     What Json.NET says is wrong with a JSONPath, or null when it is valid. Only the syntax is judged, against an
    ///     empty object; each caller words its own message, because each names a different field.
    /// </summary>
    internal static string? PathProblem(string path)
    {
        try
        {
            _ = new JObject().SelectTokens(path).ToList();
            return null;
        }
        catch (JsonException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>
    ///     What Json.NET says is wrong with a value, without the " Path '…'" tail: its line and position refer to a JSON
    ///     copy of the file, not to the file itself, so the caller names the key instead (see <see cref="KeyOf" />).
    /// </summary>
    internal static string ReasonOf(JsonException exception) => exception.Message.Split(" Path '")[0];

    /// <summary>A number as a double; an integer beyond long (Json.NET holds it as a BigInteger) included.</summary>
    internal static double ToDouble(JToken number) =>
        number is JValue { Value: System.Numerics.BigInteger big } ? (double)big : number.Value<double>();

    /// <summary>A number as a decimal; an integer beyond long included. The caller keeps it within decimal's range.</summary>
    internal static decimal ToDecimal(JToken number) =>
        number is JValue { Value: System.Numerics.BigInteger big } ? (decimal)big : number.Value<decimal>();

    // A field the model holds as text (a header, a query parameter, a pattern) that the file wrote as a boolean is read
    // as the file wrote it: YAML `true` is "true", where Newtonsoft's own conversion gives "True". Every other token
    // is converted as before.
    private sealed class TextValueConverter : JsonConverter<string?>
    {
        public override string? ReadJson(JsonReader reader, Type objectType, string? existingValue, bool hasExistingValue,
            JsonSerializer serializer) =>
            reader.TokenType == JsonToken.Boolean
                ? ToInvariantString(new JValue(reader.Value))
                : JToken.Load(reader).ToObject<string?>();

        public override bool CanWrite => false;

        public override void WriteJson(JsonWriter writer, string? value, JsonSerializer serializer) =>
            throw new NotSupportedException();
    }
}
