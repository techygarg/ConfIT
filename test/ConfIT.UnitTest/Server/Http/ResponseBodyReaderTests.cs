namespace ConfIT.UnitTest.Server.Http;

public class ResponseBodyReaderTests
{
    private const string JsonContentType = "application/json; charset=utf-8";

    private static HttpResponseMessage Respond(string content, string? contentType = JsonContentType)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(content))
        };

        if (contentType is not null)
            response.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);

        return response;
    }

    private static async Task<(JToken Body, ResponseBodyInfo Info)> Read(string content, string? contentType = JsonContentType)
    {
        using var response = Respond(content, contentType);
        var body = await ResponseBodyReader.Read(response);
        return (body, ResponseBodyInfo.Of(body)!);
    }

    #region Empty bodies

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\r\n\t ")]
    public async Task Read_EmptyOrWhitespaceContent_ReturnsNullTokenMarkedEmpty(string content)
    {
        // When
        var (body, info) = await Read(content);

        // Then
        body.Type.Should().Be(JTokenType.Null);
        info.Kind.Should().Be(ResponseBodyKind.Empty);
    }

    #endregion

    #region JSON bodies

    [Fact]
    public async Task Read_JsonObject_ReturnsTheParsedTokenMarkedJson()
    {
        // Given
        const string Content = """{"id":7,"tags":["a","b"]}""";

        // When
        var (body, info) = await Read(Content);

        // Then
        JToken.DeepEquals(body, JToken.Parse(Content)).Should().BeTrue();
        info.Kind.Should().Be(ResponseBodyKind.Json);
    }

    [Fact]
    public async Task Read_JsonNullLiteral_ReturnsNullTokenMarkedJsonNotEmpty()
    {
        // When
        var (body, info) = await Read("null");

        // Then
        body.Type.Should().Be(JTokenType.Null);
        info.Kind.Should().Be(ResponseBodyKind.Json);
    }

    [Fact]
    public async Task Read_QuotedJsonString_ReturnsStringTokenMarkedJson()
    {
        // When
        var (body, info) = await Read("\"OK\"");

        // Then
        body.Should().BeOfType<JValue>().Which.Value<string>().Should().Be("OK");
        info.Kind.Should().Be(ResponseBodyKind.Json);
    }

    [Fact]
    public async Task Read_JsonWithIsoDateString_ParsesTheDateExactlyAsJTokenParseDoes()
    {
        // When
        var (body, _) = await Read("""{"createdAt":"2023-01-02T03:04:05Z"}""");

        // Then
        body["createdAt"]!.Type.Should().Be(JTokenType.Date);
    }

    #endregion

    #region Non-JSON bodies

    [Theory]
    [InlineData("OK")]
    [InlineData("<html><body>Bad Gateway</body></html>")]
    [InlineData("""{"id":""")]
    [InlineData("""{"id":7} trailing""")]
    public async Task Read_TextContentType_ReturnsItsRawTextMarkedText(string content)
    {
        // When — a text/* label makes the body text, whatever it looks like
        var (body, info) = await Read(content, "text/html");

        // Then
        body.Should().BeOfType<JValue>().Which.Value<string>().Should().Be(content);
        info.Kind.Should().Be(ResponseBodyKind.Text);
        info.Text.Should().Be(content);
    }

    #endregion

    #region Body kind follows Content-Type

    [Theory]
    [InlineData("application/json", "Json")]
    [InlineData("application/json; charset=utf-8", "Json")]
    [InlineData("APPLICATION/JSON", "Json")]
    [InlineData("application/problem+json", "Json")]
    [InlineData("application/vnd.api+json", "Json")]
    [InlineData(null, "Json")]
    [InlineData("application/octet-stream", "Json")]
    public async Task Read_JsonContentWithAJsonOrUnknownOrMissingType_IsJson(string? contentType, string kind)
    {
        // When
        var (body, info) = await Read("""{"id":1}""", contentType);

        // Then
        info.Kind.ToString().Should().Be(kind);
        body["id"]!.Value<int>().Should().Be(1);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("text/html; charset=utf-8")]
    [InlineData("text/csv")]
    public async Task Read_JsonContentServedAsText_IsText(string contentType)
    {
        // When
        var (body, info) = await Read("""{"id":1}""", contentType);

        // Then — the kind follows the label, so the JSON stays text
        info.Kind.Should().Be(ResponseBodyKind.Text);
        body.Should().BeOfType<JValue>().Which.Value<string>().Should().Be("""{"id":1}""");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/octet-stream")]
    public async Task Read_NonJsonContentWithAMissingOrUnknownType_IsText(string? contentType)
    {
        // When
        var (body, info) = await Read("OK", contentType);

        // Then
        info.Kind.Should().Be(ResponseBodyKind.Text);
        body.Value<string>().Should().Be("OK");
    }

    [Theory]
    [InlineData("application/xml")]
    [InlineData("text/xml")]
    [InlineData("application/soap+xml; charset=utf-8")]
    [InlineData("application/atom+xml")]
    public async Task Read_WellFormedXmlWithAnXmlType_IsXmlConvertedToJson(string contentType)
    {
        // When
        var (body, info) = await Read("<user><id>7</id><name>Alice</name></user>", contentType);

        // Then
        info.Kind.Should().Be(ResponseBodyKind.Xml);
        info.Text.Should().Be("<user><id>7</id><name>Alice</name></user>");
        body["user"]!["name"]!.Value<string>().Should().Be("Alice");
    }

    [Theory]
    [InlineData("application/json", "<html>Bad Gateway</html>")]
    [InlineData("application/problem+json", "oops")]
    [InlineData("application/json", """{"id":""")]
    [InlineData("application/xml", "<user><id>7</user>")]
    [InlineData("text/xml", "not xml at all")]
    [InlineData("application/xml", "<!DOCTYPE x [<!ENTITY e 'v'>]><x>&e;</x>")]
    public async Task Read_BodyThatContradictsItsJsonOrXmlType_IsNotJsonWithItsRawText(string contentType, string content)
    {
        // When
        var (body, info) = await Read(content, contentType);

        // Then
        info.Kind.Should().Be(ResponseBodyKind.NotJson);
        body.Should().BeOfType<JValue>().Which.Value<string>().Should().Be(content);
        info.Text.Should().Be(content);
    }

    [Theory]
    [InlineData("{\"id\":1}", "application/json")]
    [InlineData("OK", "text/plain")]
    [InlineData("<a/>", "application/xml")]
    [InlineData("  padded  ", "text/plain")]
    public async Task Read_AnyKind_KeepsTheRawTextOnTheAnnotation(string content, string contentType)
    {
        // When
        var (_, info) = await Read(content, contentType);

        // Then
        info.Text.Should().Be(content);
    }

    #endregion

    #region Unknown charset

    [Fact]
    public async Task Read_UnknownCharsetWithJsonContent_DecodesItAsUtf8()
    {
        // When
        var (body, info) = await Read("""{"name":"café"}""", "application/json; charset=bogus-charset");

        // Then
        body["name"]!.Value<string>().Should().Be("café");
        info.Kind.Should().Be(ResponseBodyKind.Json);
    }

    [Fact]
    public async Task Read_UnknownCharsetWithTextContent_ReturnsRawTextMarkedText()
    {
        // When
        var (body, info) = await Read("service is down", "text/plain; charset=bogus-charset");

        // Then
        body.Value<string>().Should().Be("service is down");
        info.Kind.Should().Be(ResponseBodyKind.Text);
        info.ContentType.Should().Be("text/plain; charset=bogus-charset");
    }

    [Fact]
    public async Task Read_UnknownCharsetWithEmptyContent_ReturnsNullTokenMarkedEmpty()
    {
        // When
        var (body, info) = await Read(string.Empty, "text/plain; charset=bogus-charset");

        // Then
        body.Type.Should().Be(JTokenType.Null);
        info.Kind.Should().Be(ResponseBodyKind.Empty);
    }

    #endregion

    #region Content type

    [Fact]
    public async Task Read_ContentTypeHeader_IsRecordedOnTheAnnotation()
    {
        // When
        var (_, info) = await Read("{}", JsonContentType);

        // Then
        info.ContentType.Should().Be(JsonContentType);
    }

    [Fact]
    public async Task Read_NoContentTypeHeader_RecordsNoContentType()
    {
        // When
        var (_, info) = await Read("{}", contentType: null);

        // Then
        info.ContentType.Should().BeNull();
    }

    #endregion
}
