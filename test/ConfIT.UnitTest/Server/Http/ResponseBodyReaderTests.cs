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
    public async Task Read_ContentThatIsNotJson_ReturnsItsRawTextMarkedNotJson(string content)
    {
        // When
        var (body, info) = await Read(content, "text/html");

        // Then
        body.Should().BeOfType<JValue>().Which.Value<string>().Should().Be(content);
        info.Kind.Should().Be(ResponseBodyKind.NotJson);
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
    public async Task Read_UnknownCharsetWithNonJsonContent_ReturnsRawTextMarkedNotJson()
    {
        // When
        var (body, info) = await Read("service is down", "text/plain; charset=bogus-charset");

        // Then
        body.Value<string>().Should().Be("service is down");
        info.Kind.Should().Be(ResponseBodyKind.NotJson);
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
