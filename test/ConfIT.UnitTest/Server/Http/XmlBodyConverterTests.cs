using System.Xml;

namespace ConfIT.UnitTest.Server.Http;

public class XmlBodyConverterTests
{
    [Fact]
    public void ToJson_NestedElements_BecomeNestedObjectsWithTextLeaves() =>
        XmlBodyConverter.ToJson("<user><id>7</id><address><city>Paris</city></address></user>")
            .ToString(Newtonsoft.Json.Formatting.None)
            .Should().Be("""{"user":{"id":"7","address":{"city":"Paris"}}}""");

    [Fact]
    public void ToJson_SingleChildElement_IsAnObject()
    {
        // When
        var json = XmlBodyConverter.ToJson("<root><item><sku>A1</sku></item></root>");

        // Then
        json["root"]!["item"].Should().BeOfType<JObject>();
    }

    [Fact]
    public void ToJson_RepeatedChildElement_IsAnArrayOfObjects()
    {
        // When
        var json = XmlBodyConverter.ToJson("<root><item><sku>A1</sku></item><item><sku>B2</sku></item></root>");

        // Then
        var items = json["root"]!["item"].Should().BeOfType<JArray>().Subject;
        items.Should().HaveCount(2);
        items[1]["sku"]!.Value<string>().Should().Be("B2");
    }

    [Fact]
    public void ToJson_Attributes_AreNamedWithAnAtSign() =>
        XmlBodyConverter.ToJson("""<user id="7"><name>Alice</name></user>""")["user"]!["@id"]!.Value<string>().Should().Be("7");

    [Fact]
    public void ToJson_LeafThatLooksLikeANumberOrADate_StaysText()
    {
        // When
        var json = XmlBodyConverter.ToJson("<r><n>42</n><d>2026-01-01T10:00:00Z</d><b>true</b></r>");

        // Then
        json["r"]!["n"]!.Type.Should().Be(JTokenType.String);
        json["r"]!["d"]!.Type.Should().Be(JTokenType.String);
        json["r"]!["d"]!.Value<string>().Should().Be("2026-01-01T10:00:00Z");
        json["r"]!["b"]!.Type.Should().Be(JTokenType.String);
    }

    [Fact]
    public void ToJson_XmlDeclaration_IsNotPartOfTheJson() =>
        XmlBodyConverter.ToJson("<?xml version=\"1.0\" encoding=\"utf-8\"?><a><b>1</b></a>").Properties()
            .Select(property => property.Name).Should().Equal("a");

    [Fact]
    public void ToJson_MalformedXml_ThrowsXmlException() =>
        ((Action)(() => XmlBodyConverter.ToJson("<a><b></a>"))).Should().Throw<XmlException>();

    [Fact]
    public void ToJson_DocumentWithADoctype_IsRejected() =>
        ((Action)(() => XmlBodyConverter.ToJson("<!DOCTYPE a [<!ENTITY e 'v'>]><a>&e;</a>"))).Should().Throw<XmlException>();
}
