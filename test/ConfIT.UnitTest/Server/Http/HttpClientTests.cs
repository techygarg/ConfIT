using System.Web;

namespace ConfIT.UnitTest.Server.Http;

public class HttpClientTests
{
    private const string BaseUrl          = "http://test.com";
    private const string DefaultPath      = "/api/test";
    private const string DefaultAuthToken = "Bearer test-token";

    private static readonly JToken DefaultRequestBody = JToken.Parse("{ \"key\": \"value\" }");

    private readonly Mock<IAuthTokenProvider>  _mockAuthTokenProvider;
    private readonly Mock<HttpMessageHandler>  _mockHttpMessageHandler;
    private readonly TestHttpClient            _testHttpClient;

    public HttpClientTests()
    {
        _mockHttpMessageHandler = new Mock<HttpMessageHandler>();
        _mockAuthTokenProvider  = new Mock<IAuthTokenProvider>();
        var client              = new HttpClient(_mockHttpMessageHandler.Object) { BaseAddress = new Uri(BaseUrl) };
        _testHttpClient         = new TestHttpClient(client, _mockAuthTokenProvider.Object);
    }

    private static TestApi CreateTestApi(
        string method,
        string path                              = DefaultPath,
        JToken? body                             = null,
        Dictionary<string, string>? headers      = null,
        Dictionary<string, string>? queryParams  = null)
    {
        return new TestApi
        {
            Request = new HttpTestRequest
            {
                Method  = method,
                Path    = path,
                Body    = body,
                Headers = headers,
                Params  = queryParams
            }
        };
    }

    private static Dictionary<string, string> QueryParams(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => pair.Value);

    private void SetupMockHandler(HttpStatusCode statusCode)
    {
        _mockHttpMessageHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(statusCode));
    }

    private void VerifyHttpCall(HttpMethod method, string path, Times times)
    {
        _mockHttpMessageHandler
            .Protected()
            .Verify("SendAsync", times,
                ItExpr.Is<HttpRequestMessage>(req =>
                    req.Method == method &&
                    req.RequestUri != null &&
                    req.RequestUri.ToString() == $"{BaseUrl}{path}"),
                ItExpr.IsAny<CancellationToken>());
    }

    private void VerifyHttpCallWithHeaders(Dictionary<string, string> headers)
    {
        _mockHttpMessageHandler.Protected()
            .Verify("SendAsync", Times.Once(),
                ItExpr.Is<HttpRequestMessage>(req =>
                    headers.All(header =>
                        req.Headers.Contains(header.Key) &&
                        req.Headers.GetValues(header.Key).First() == header.Value)),
                ItExpr.IsAny<CancellationToken>());
    }

    private void VerifyAuthorizationHeader(string expectedToken)
    {
        _mockHttpMessageHandler.Protected()
            .Verify("SendAsync", Times.Once(),
                ItExpr.Is<HttpRequestMessage>(req =>
                    req.Headers.Authorization != null &&
                    req.Headers.Authorization.ToString() == expectedToken),
                ItExpr.IsAny<CancellationToken>());
    }

    private void VerifyHttpCallToBaseUrl()
    {
        _mockHttpMessageHandler.Protected()
            .Verify("SendAsync", Times.Once(),
                ItExpr.Is<HttpRequestMessage>(req =>
                    req.Method == HttpMethod.Get &&
                    req.RequestUri != null &&
                    req.RequestUri.ToString() == $"{BaseUrl}/"),
                ItExpr.IsAny<CancellationToken>());
    }

    private void VerifyEmptyRequestContent()
    {
        _mockHttpMessageHandler.Protected()
            .Verify("SendAsync", Times.Once(),
                ItExpr.Is<HttpRequestMessage>(req =>
                    req.Content != null &&
                    req.Content.ReadAsStringAsync().Result == string.Empty),
                ItExpr.IsAny<CancellationToken>());
    }

    private async Task<SentRequest> ExecuteAndCapture(TestApi testApi)
    {
        SentRequest? sent = null;
        _mockHttpMessageHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Callback<HttpRequestMessage, CancellationToken>((request, _) =>
                sent = new SentRequest(request.RequestUri!, request.Content?.ReadAsStringAsync().Result))
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK));

        await _testHttpClient.Execute(testApi);

        return sent!;
    }

    private static Dictionary<string, string?> DecodedQuery(Uri uri)
    {
        var query = HttpUtility.ParseQueryString(uri.Query);
        return query.AllKeys.ToDictionary(key => key!, key => query[key]);
    }

    private sealed record SentRequest(Uri Uri, string? Body);

    public class HttpMethodTests : HttpClientTests
    {
        [Fact]
        public async Task Execute_GetMethod_SendsGetRequest()
        {
            // Given
            var testApi = CreateTestApi("GET");
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCall(HttpMethod.Get, DefaultPath, Times.Once());
        }

        [Fact]
        public async Task Execute_PostWithBody_SendsPostRequest()
        {
            // Given
            var testApi = CreateTestApi("POST", body: DefaultRequestBody);
            SetupMockHandler(HttpStatusCode.Created);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            VerifyHttpCall(HttpMethod.Post, DefaultPath, Times.Once());
        }

        [Fact]
        public async Task Execute_PutWithBody_SendsPutRequest()
        {
            // Given
            var testApi = CreateTestApi("PUT", body: DefaultRequestBody);
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCall(HttpMethod.Put, DefaultPath, Times.Once());
        }

        [Fact]
        public async Task Execute_PatchWithBody_SendsPatchRequest()
        {
            // Given
            var testApi = CreateTestApi("PATCH", body: DefaultRequestBody);
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCall(HttpMethod.Patch, DefaultPath, Times.Once());
        }

        [Fact]
        public async Task Execute_DeleteMethod_SendsDeleteRequest()
        {
            // Given
            var testApi = CreateTestApi("DELETE");
            SetupMockHandler(HttpStatusCode.NoContent);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
            VerifyHttpCall(HttpMethod.Delete, DefaultPath, Times.Once());
        }
    }

    public class HeaderTests : HttpClientTests
    {
        [Fact]
        public async Task Execute_WithCustomHeaders_IncludesHeadersInRequest()
        {
            // Given
            var headers = new Dictionary<string, string> { { "Custom-Header", "TestValue" } };
            var testApi = CreateTestApi("GET", headers: headers);
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCallWithHeaders(headers);
        }

        [Fact]
        public async Task Execute_WithAuthToken_IncludesAuthorizationHeader()
        {
            // Given
            var testApi = CreateTestApi("GET");
            _mockAuthTokenProvider.Setup(x => x.HeaderKey()).Returns("Authorization");
            _mockAuthTokenProvider.Setup(x => x.Token()).Returns(DefaultAuthToken);
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyAuthorizationHeader(DefaultAuthToken);
        }

        [Fact]
        public async Task Execute_WithApiKeyAuth_UsesCustomHeader()
        {
            // Given
            var testApi = CreateTestApi("GET");
            _mockAuthTokenProvider.Setup(x => x.HeaderKey()).Returns("X-API-Key");
            _mockAuthTokenProvider.Setup(x => x.Token()).Returns("my-api-key");
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCallWithHeaders(new Dictionary<string, string> { { "X-API-Key", "my-api-key" } });
        }

        [Fact]
        public async Task Execute_WithMultipleHeaders_IncludesAllInRequest()
        {
            // Given
            var headers = new Dictionary<string, string>
            {
                { "Header1", "Value1" },
                { "Header2", "Value2" },
                { "Header3", "Value3" }
            };
            var testApi = CreateTestApi("GET", headers: headers);
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCallWithHeaders(headers);
        }

        [Fact]
        public async Task Execute_NullHeaders_DoesNotThrow()
        {
            // Given
            var testApi = CreateTestApi("GET", headers: null);
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCall(HttpMethod.Get, DefaultPath, Times.Once());
        }
    }

    public class QueryParamTests : HttpClientTests
    {
        [Theory]
        [InlineData("GET")]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        public async Task Execute_ParamsProvided_AppendsQueryStringToPath(string method)
        {
            // Given
            var testApi = CreateTestApi(method, queryParams: QueryParams(("page", "2")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?page=2");
        }

        [Fact]
        public async Task Execute_MultipleParams_SendsEveryParam()
        {
            // Given
            var testApi = CreateTestApi("GET", queryParams: QueryParams(("page", "2"), ("size", "10")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            DecodedQuery(sent.Uri).Should().Equal(new Dictionary<string, string?> { ["page"] = "2", ["size"] = "10" });
        }

        [Fact]
        public async Task Execute_PostWithParams_KeepsRequestBody()
        {
            // Given
            var testApi = CreateTestApi("POST", body: DefaultRequestBody, queryParams: QueryParams(("dryRun", "true")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Body.Should().Be(DefaultRequestBody.ToString());
        }

        [Fact]
        public async Task Execute_EmptyPathWithParams_AppendsQueryToBaseUrl()
        {
            // Given
            var testApi = CreateTestApi("GET", "", queryParams: QueryParams(("page", "2")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be("/?page=2");
        }

        [Theory]
        [InlineData("user@example.com", "user%40example.com")]
        [InlineData("two words", "two%20words")]
        [InlineData("a&b", "a%26b")]
        [InlineData("a=b", "a%3Db")]
        [InlineData("1+1", "1%2B1")]
        [InlineData("café", "caf%C3%A9")]
        [InlineData("50%", "50%25")]
        [InlineData("a#b", "a%23b")]
        [InlineData("a?b", "a%3Fb")]
        [InlineData("a\r\nb", "a%0D%0Ab")]
        public async Task Execute_ParamValueWithReservedCharacter_PercentEncodesValue(string value, string encoded)
        {
            // Given
            var testApi = CreateTestApi("GET", queryParams: QueryParams(("q", value)));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?q={encoded}");
        }

        [Fact]
        public async Task Execute_ParamValueWithQuerySyntax_RoundTripsAsSingleParameter()
        {
            // Given
            const string value = "x&admin=true #frag+1 100%?/é@";
            var testApi = CreateTestApi("GET", queryParams: QueryParams(("q", value)));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            DecodedQuery(sent.Uri).Should().Equal(new Dictionary<string, string?> { ["q"] = value });
        }

        [Fact]
        public async Task Execute_ParamKeyWithReservedCharacters_PercentEncodesKey()
        {
            // Given
            var testApi = CreateTestApi("GET", queryParams: QueryParams(("a&b c", "1")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?a%26b%20c=1");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task Execute_ParamValueNullOrEmpty_SendsKeyWithEmptyValue(string? value)
        {
            // Given
            var testApi = CreateTestApi("GET", queryParams: QueryParams(("flag", value!)));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?flag=");
        }

        [Fact]
        public async Task Execute_PathWithQuery_JoinsParamsWithAmpersand()
        {
            // Given
            var testApi = CreateTestApi("GET", $"{DefaultPath}?status=active", queryParams: QueryParams(("page", "2")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?status=active&page=2");
        }

        [Theory]
        [InlineData("/api/test?status=old")]
        [InlineData("/api/test?status=old&status=older")]
        public async Task Execute_ParamKeyAlsoInPathQuery_SendsOnlyParamsValue(string path)
        {
            // Given
            var testApi = CreateTestApi("GET", path, queryParams: QueryParams(("status", "new")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?status=new");
        }

        [Fact]
        public async Task Execute_ParamKeyAlsoInPathQuery_KeepsOtherPathQueryPairs()
        {
            // Given
            var testApi = CreateTestApi("GET", $"{DefaultPath}?keep=1&status=old", queryParams: QueryParams(("status", "new")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?keep=1&status=new");
        }

        [Fact]
        public async Task Execute_PathQueryKeyPercentEncoded_ParamsValueStillWins()
        {
            // Given
            var testApi = CreateTestApi("GET", $"{DefaultPath}?first%20name=old", queryParams: QueryParams(("first name", "new")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?first%20name=new");
        }

        [Fact]
        public async Task Execute_PathQueryKeyWithoutValue_KeptWhenParamsAddsAnotherKey()
        {
            // Given
            var testApi = CreateTestApi("GET", $"{DefaultPath}?flag", queryParams: QueryParams(("page", "2")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?flag&page=2");
        }

        [Fact]
        public async Task Execute_PathQueryKeyWithoutValue_ReplacedWhenParamsHasSameKey()
        {
            // Given
            var testApi = CreateTestApi("GET", $"{DefaultPath}?flag", queryParams: QueryParams(("flag", "true")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?flag=true");
        }

        [Fact]
        public async Task Execute_ParamKeyDiffersByCaseFromPathQueryKey_SendsBothKeys()
        {
            // Given
            var testApi = CreateTestApi("GET", $"{DefaultPath}?Status=old", queryParams: QueryParams(("status", "new")));

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be($"{DefaultPath}?Status=old&status=new");
        }

        [Theory]
        [InlineData("/api/test")]
        [InlineData("/api/test?status=active")]
        public async Task Execute_NullParams_LeavesPathUntouched(string path)
        {
            // Given
            var testApi = CreateTestApi("GET", path, queryParams: null);

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be(path);
        }

        [Theory]
        [InlineData("/api/test")]
        [InlineData("/api/test?status=active")]
        public async Task Execute_EmptyParams_LeavesPathUntouched(string path)
        {
            // Given
            var testApi = CreateTestApi("GET", path, queryParams: new Dictionary<string, string>());

            // When
            var sent = await ExecuteAndCapture(testApi);

            // Then
            sent.Uri.PathAndQuery.Should().Be(path);
        }
    }

    public class EdgeCaseTests : HttpClientTests
    {
        [Fact]
        public async Task Execute_EmptyPath_SendsToBaseUrl()
        {
            // Given
            var testApi = CreateTestApi("GET", "");
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCallToBaseUrl();
        }

        [Fact]
        public async Task Execute_NullBody_SendsEmptyContent()
        {
            // Given
            var testApi = CreateTestApi("POST", body: null);
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyEmptyRequestContent();
        }

        [Fact]
        public async Task Execute_LowercaseMethod_SendsNormalizedRequest()
        {
            // Given
            var testApi = CreateTestApi("get");
            SetupMockHandler(HttpStatusCode.OK);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            VerifyHttpCall(HttpMethod.Get, DefaultPath, Times.Once());
        }

        [Fact]
        public async Task Execute_ServerReturnsError_ReturnsErrorStatusCode()
        {
            // Given
            var testApi = CreateTestApi("GET");
            SetupMockHandler(HttpStatusCode.InternalServerError);

            // When
            var response = await _testHttpClient.Execute(testApi);

            // Then
            response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }
    }

    public class ValidationTests : HttpClientTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        public void Create_InvalidServerUrl_ThrowsArgumentException(string serverUrl)
        {
            // When
            var action = () => TestHttpClient.Create(serverUrl, _mockAuthTokenProvider.Object);

            // Then
            action.Should().Throw<ArgumentException>()
                .WithMessage("Server URL cannot be null or empty*")
                .WithParameterName(nameof(serverUrl));
        }

        [Fact]
        public void Create_ValidServerUrl_ReturnsInstance()
        {
            // When
            var client = TestHttpClient.Create(BaseUrl, _mockAuthTokenProvider.Object);

            // Then
            client.Should().NotBeNull();
        }

        [Fact]
        public void Constructor_NullHttpClient_ThrowsArgumentNullException()
        {
            // When
            var action = () => new TestHttpClient(null);

            // Then
            action.Should().Throw<ArgumentNullException>().WithParameterName("client");
        }

        [Fact]
        public async Task Execute_NullTestApi_ThrowsArgumentNullException()
        {
            // When
            var action = () => _testHttpClient.Execute(null);

            // Then
            await action.Should().ThrowAsync<ArgumentNullException>().WithParameterName("testApi");
        }

        [Fact]
        public async Task Execute_UnsupportedMethod_ThrowsNotSupportedException()
        {
            // Given
            var testApi = CreateTestApi("HEAD");

            // When
            var action = () => _testHttpClient.Execute(testApi);

            // Then
            await action.Should().ThrowAsync<NotSupportedException>()
                .WithMessage("HTTP method 'HEAD' is not supported.");
        }
    }

    public class DisposalTests : HttpClientTests
    {
        [Fact]
        public void Dispose_Called_DisposesUnderlyingHttpClient()
        {
            // Given
            var handler       = new DisposeTrackingHandler();
            var client        = new HttpClient(handler);
            var testHttpClient = new TestHttpClient(client);

            // When
            testHttpClient.Dispose();

            // Then
            handler.WasDisposed.Should().BeTrue();
        }
    }

    private class DisposeTrackingHandler : HttpMessageHandler
    {
        public bool WasDisposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) WasDisposed = true;
            base.Dispose(disposing);
        }
    }
}
