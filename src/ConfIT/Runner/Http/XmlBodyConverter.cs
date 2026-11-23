using System.IO;
using System.Xml;
using System.Xml.Linq;
using Newtonsoft.Json;

namespace ConfIT.Runner.Http;

/// <summary>
///     Turns an XML response body into the JSON object a test asserts against. The rule is Newtonsoft's, and it is
///     documented for test authors: the root element is the only key; an element with children is an object; a leaf is
///     its text, always a string; attributes are <c>@name</c>; an element that repeats under one parent is an array and
///     a single occurrence is an object. A DOCTYPE is not allowed, which closes the external-entity and
///     entity-expansion routes.
/// </summary>
internal static class XmlBodyConverter
{
    /// <exception cref="XmlException">the text is not well-formed XML, or contains a DOCTYPE</exception>
    internal static JObject ToJson(string xml)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), settings);

        var document = XDocument.Load(reader);
        document.Declaration = null;

        // DateParseHandling.None: a leaf such as 2026-01-01 stays the text it was, as everything else in XML is.
        using var json = new JsonTextReader(new StringReader(JsonConvert.SerializeXNode(document)))
        {
            DateParseHandling = DateParseHandling.None
        };
        return JObject.Load(json);
    }
}
