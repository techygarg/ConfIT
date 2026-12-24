using ConfIT.Runner.Mock;

namespace ConfIT.UnitTest.Runner.Mock;

public class HttpMockServerTests
{
    private const string GraphqlPath = "/graphql";

    [Fact]
    public async Task Initialize_TwoGraphqlInteractionsSamePath_EachReturnsOwnResponse()
    {
        // Given
        var url = $"http://localhost:{TestPort.GetFree()}";

        var requestBodyA  = JToken.Parse("{'query': 'query A { a }'}");
        var requestBodyB  = JToken.Parse("{'query': 'query B { b }'}");
        var responseBodyA = JToken.Parse("{'data': {'a': 1}}");
        var responseBodyB = JToken.Parse("{'data': {'b': 2}}");

        var mock = new TestMock
        {
            Interactions =
            [
                new MockInteraction
                {
                    Request  = new HttpTestRequest  { Method = "POST", Path = GraphqlPath, Body = requestBodyA },
                    Response = new HttpTestResponse { StatusCode = 200, Body = responseBodyA }
                },
                new MockInteraction
                {
                    Request  = new HttpTestRequest  { Method = "POST", Path = GraphqlPath, Body = requestBodyB },
                    Response = new HttpTestResponse { StatusCode = 200, Body = responseBodyB }
                }
            ]
        };

        using var httpMockServer = new HttpMockServer(url, false);
        httpMockServer.Initialize(mock);

        using var httpClient = new HttpClient { BaseAddress = new Uri(url) };

        // When
        var (statusCodeA, actualBodyA) = await PostGraphqlRequest(httpClient, requestBodyA);
        var (statusCodeB, actualBodyB) = await PostGraphqlRequest(httpClient, requestBodyB);

        // Then
        statusCodeA.Should().Be(HttpStatusCode.OK);
        JToken.DeepEquals(actualBodyA, responseBodyA).Should().BeTrue();

        statusCodeB.Should().Be(HttpStatusCode.OK);
        JToken.DeepEquals(actualBodyB, responseBodyB).Should().BeTrue();
    }

    [Fact]
    public void Initialize_StubWithAnUnsupportedMethod_FailsNamingIt()
    {
        // Given
        using var server = new HttpMockServer($"http://localhost:{TestPort.GetFree()}", false);
        var mock = new TestMock { Interactions = [Stub("HEAD")] };

        // When
        var act = () => server.Initialize(mock);

        // Then
        act.Should().Throw<NotSupportedException>().WithMessage("*HTTP method 'HEAD' is not supported.*");
    }

    [Fact]
    public void Initialize_StubWithAnUnsupportedMethod_NamesTheInteraction()
    {
        // Given
        using var server = new HttpMockServer($"http://localhost:{TestPort.GetFree()}", false);
        var mock = new TestMock { Interactions = [Stub("FETCH")] };

        // When
        var act = () => server.Initialize(mock);

        // Then
        act.Should().Throw<NotSupportedException>().WithMessage("mock.interactions[0]*'FETCH' is not supported*");
    }

    [Fact]
    public async Task Initialize_StubWithALowerCaseMethod_AnswersTheCall()
    {
        // Given
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var server = new HttpMockServer(url, false);
        server.Initialize(new TestMock { Interactions = [Stub("post")] });
        using var client = new HttpClient();

        // When
        var response = await client.PostAsync($"{url}/api/demo", new StringContent("{}"));

        // Then
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Initialize_GraphqlStubCalledByAJsonClient_Answers()
    {
        // Given — a GraphQL stub hydrated as a test file's is, called with .NET's own JSON content type (charset included)
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var server = new HttpMockServer(url, false);
        var test = new TestCase
        {
            Api  = new TestApi { Request = new HttpTestRequest { Method = "GET", Path = "/x" }, Response = new HttpTestResponse { StatusCode = 200 } },
            Mock = new TestMock
            {
                Interactions =
                [
                    new MockInteraction
                    {
                        Request  = new HttpTestRequest { Path = GraphqlPath, Graphql = new GraphqlRequest { Query = "query { dep }" } },
                        Response = new HttpTestResponse { StatusCode = 200, Body = JToken.Parse("{'data': {}}") }
                    }
                ]
            }
        };
        server.Initialize(TestCaseResolver.Resolve(test, null, null).Mock!);
        using var client = new HttpClient();

        // When
        var response = await client.PostAsync($"{url}{GraphqlPath}",
            new StringContent("{\"query\":\"query { dep }\"}", System.Text.Encoding.UTF8, "application/json"));

        // Then
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Initialize_StubPathWithAQueryString_MatchesTheCallWithThatQuery()
    {
        // Given — written the way api.request.path accepts a query
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var server = new HttpMockServer(url, false);
        server.Initialize(new TestMock { Interactions = [ new MockInteraction
        {
            Request  = new HttpTestRequest { Method = "GET", Path = "/api/demo?email=a%40b.c" },
            Response = new HttpTestResponse { StatusCode = 200, Body = new JObject() }
        } ] });
        using var client = new HttpClient();

        // When
        var matching = await client.GetAsync($"{url}/api/demo?email=a%40b.c");
        var other    = await client.GetAsync($"{url}/api/demo?email=x%40y.z");

        // Then
        matching.StatusCode.Should().Be(HttpStatusCode.OK);
        other.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Initialize_StubWithABooleanBody_AnswersValidJson()
    {
        // Given
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var server = new HttpMockServer(url, false);
        server.Initialize(new TestMock { Interactions = [ new MockInteraction
        {
            Request  = new HttpTestRequest { Method = "GET", Path = "/api/flag" },
            Response = new HttpTestResponse { StatusCode = 200, Body = new JValue(true) }
        } ] });
        using var client = new HttpClient();

        // When
        var text = await client.GetStringAsync($"{url}/api/flag");

        // Then
        text.Should().Be("true");
    }

    [Fact]
    public async Task Initialize_StubPathQueryWithAPlus_MatchesTheSpaceItEncodes()
    {
        // Given
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var server = new HttpMockServer(url, false);
        server.Initialize(new TestMock { Interactions = [ new MockInteraction
        {
            Request  = new HttpTestRequest { Method = "GET", Path = "/api/search?q=a+b" },
            Response = new HttpTestResponse { StatusCode = 200, Body = new JObject() }
        } ] });
        using var client = new HttpClient();

        // When
        var response = await client.GetAsync($"{url}/api/search?q=a+b");

        // Then
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public void Initialize_StubPathQueryRepeatingAKey_FailsNamingIt()
    {
        // Given
        using var server = new HttpMockServer($"http://localhost:{TestPort.GetFree()}", false);
        var mock = new TestMock { Interactions = [ new MockInteraction
        {
            Request  = new HttpTestRequest { Method = "GET", Path = "/api/items?tag=a&tag=b" },
            Response = new HttpTestResponse { StatusCode = 200, Body = new JObject() }
        } ] };

        // When
        var act = () => server.Initialize(mock);

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("mock.interactions[0]*'tag'*");
    }

    [Fact]
    public void Describe_StubPathWithAQueryAndParams_ShowsOneQuery() =>
        MockStub.Describe(new HttpTestRequest
        {
            Method = "get", Path = "/api/demo?a=1",
            Params = new Dictionary<string, string> { ["b"] = "2" }
        }).Should().Be("GET /api/demo?a=1&b=2");

    [Fact]
    public void Constructor_PortHeldByAnotherTestsServer_FailsNamingTheUrlAndTheFix()
    {
        // Given — two test classes in parallel on one mock.url
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var first = new HttpMockServer(url, false);

        // When
        var act = () => new HttpMockServer(url, false);

        // Then
        act.Should().Throw<InvalidOperationException>().WithMessage($"mock.url {url} is in use*[Collection]*base.Dispose()*");
    }

    [Fact]
    public void Dispose_ThenANewServerOnTheSameUrl_StartsEveryTime()
    {
        // Given — a suite's first test builds its mock server right after the setup hook's server was disposed
        var url = $"http://localhost:{TestPort.GetFree()}";

        // When
        var act = () =>
        {
            for (var round = 0; round < 25; round++)
                new HttpMockServer(url, false).Dispose();
        };

        // Then — the port is free again the moment Dispose returns
        act.Should().NotThrow();
    }

    [Fact]
    public void Initialize_StubWithNoPath_FailsNamingTheInteraction()
    {
        // Given
        using var server = new HttpMockServer($"http://localhost:{TestPort.GetFree()}", false);
        var mock = new TestMock { Interactions = [ new MockInteraction
        {
            Request  = new HttpTestRequest { Method = "GET" },
            Response = new HttpTestResponse { StatusCode = 200, Body = new JObject() }
        } ] };

        // When
        var act = () => server.Initialize(mock);

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("mock.interactions[0]: request.path is missing*");
    }

    [Fact]
    public void Initialize_StubWithAnUnsupportedMethodAndNoResponse_IsLeftOut()
    {
        // Given
        using var server = new HttpMockServer($"http://localhost:{TestPort.GetFree()}", false);
        var interaction  = Stub("HEAD");
        interaction.Response = null;

        // When
        var act = () => server.Initialize(new TestMock { Interactions = [interaction] });

        // Then
        act.Should().NotThrow();
    }

    [Fact]
    public void Initialize_InteractionWithNoRequest_IsLeftOut()
    {
        // Given
        using var server = new HttpMockServer($"http://localhost:{TestPort.GetFree()}", false);
        var interaction  = new MockInteraction { Response = new HttpTestResponse { StatusCode = 200 } };

        // When
        var act = () => server.Initialize(new TestMock { Interactions = [interaction] });

        // Then
        act.Should().NotThrow();
    }

    [Fact]
    public void Initialize_NullEntryInResponses_FailsNamingTheInteraction()
    {
        // Given
        using var server = new HttpMockServer($"http://localhost:{TestPort.GetFree()}", false);
        var interaction  = Stub("GET");
        interaction.Response  = null;
        interaction.Responses = [new HttpTestResponse { StatusCode = 200 }, null!];

        // When
        var act = () => server.Initialize(new TestMock { Interactions = [interaction] });

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("mock.interactions[0]*an entry of 'responses' is empty");
    }

    // A stub's request body is compared as it is written: a text value is the text, not a pattern, and case counts.
    [Theory]
    [InlineData("""{"q":"query G($id: Int!) { user(id: $id) }"}""", """{"q":"query G($id: Int!) { user(id: $id) }"}""", true)]
    [InlineData("""{"email":"a+b@x.com"}""", """{"email":"a+b@x.com"}""", true)]
    [InlineData("""{"price":"$5.00"}""", """{"price":"$5.00"}""", true)]
    [InlineData("""{"url":"https://a.b/c?d=e"}""", """{"url":"https://a.b/c?d=e"}""", true)]
    [InlineData("""{"title":"[draft] x"}""", """{"title":"[draft] x"}""", true)]
    [InlineData("""{"name":"cat"}""", """{"name":"concatenate"}""", false)]
    [InlineData("""{"name":"cat"}""", """{"name":"CAT"}""", false)]
    [InlineData("""{"name":"cat"}""", """{"Name":"cat"}""", false)]
    [InlineData("""{"n":"4"}""", """{"n":42}""", false)]
    [InlineData("""{"v":"^c.t$"}""", """{"v":"cat"}""", false)]
    public async Task Initialize_StubRequestBody_MatchesTheCallOnlyWhenTheTextsAreEqual(string stubBody, string sentBody, bool matches)
    {
        // Given
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var server = new HttpMockServer(url, false);
        var interaction  = Stub("POST");
        interaction.Request.Body = JsonText.Parse(stubBody);
        server.Initialize(new TestMock { Interactions = [interaction] });
        using var client = new HttpClient();

        // When
        var response = await client.PostAsync($"{url}/api/demo",
            new StringContent(sentBody, System.Text.Encoding.UTF8, "application/json"));

        // Then
        response.StatusCode.Should().Be(matches ? HttpStatusCode.OK : HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Initialize_GraphqlStubWithAVariableInItsQuery_MatchesTheCallThatSendsTheSameQuery()
    {
        // Given
        const string query = "query G($id: Int!) { user(id: $id) }";
        var url = $"http://localhost:{TestPort.GetFree()}";
        using var server = new HttpMockServer(url, false);
        var test = new TestCase
        {
            Api  = new TestApi { Request = new HttpTestRequest { Method = "GET", Path = "/x" }, Response = new HttpTestResponse { StatusCode = 200 } },
            Mock = new TestMock
            {
                Interactions =
                [
                    new MockInteraction
                    {
                        Request  = new HttpTestRequest { Path = GraphqlPath, Graphql = new GraphqlRequest { Query = query } },
                        Response = new HttpTestResponse { StatusCode = 200, Body = JToken.Parse("{'data': {}}") }
                    }
                ]
            }
        };
        server.Initialize(TestCaseResolver.Resolve(test, null, null).Mock!);
        using var client = new HttpClient();

        // When
        var response = await client.PostAsync($"{url}{GraphqlPath}",
            new StringContent(new JObject { ["query"] = query }.ToString(), System.Text.Encoding.UTF8, "application/json"));

        // Then
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static MockInteraction Stub(string method) => new()
    {
        Request  = new HttpTestRequest  { Method = method, Path = "/api/demo" },
        Response = new HttpTestResponse { StatusCode = 200, Body = new JObject() }
    };

    private static async Task<(HttpStatusCode StatusCode, JToken Body)> PostGraphqlRequest(HttpClient client, JToken requestBody)
    {
        using var content = new StringContent(requestBody.ToString(), Encoding.UTF8, "application/json");
        var response = await client.PostAsync(GraphqlPath, content);
        var body = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, JToken.Parse(body));
    }
}
