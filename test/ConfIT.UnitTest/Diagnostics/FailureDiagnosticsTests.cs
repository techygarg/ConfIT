namespace ConfIT.UnitTest.Diagnostics;

public class FailureDiagnosticsTests
{
    private static HttpExchange Exchange(HeaderRedactor? redactor = null) =>
        new(redactor ?? new HeaderRedactor(null, null));

    private static HttpRequestMessage Request(params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "http://svc.test/api/user");
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        return request;
    }

    private static string Text(IEnumerable<string> lines) => string.Join("\n", lines);

    [Fact]
    public void Render_NoRequestAttempted_ReturnsNoLines() =>
        FailureDiagnostics.Render(Exchange()).Should().BeEmpty();

    [Fact]
    public void Render_RequestAndResponse_ShowsMethodUrlHeadersBodyStatusAndElapsedTime()
    {
        // Given
        var exchange = Exchange();
        exchange.BeginRequest("POST", "http://svc.test/api/user?email=a%40b.c", "{\"name\":\"x\"}");
        exchange.RecordResponse(new HttpResponseMessage(HttpStatusCode.BadRequest) { ReasonPhrase = "Bad Request" });
        exchange.Complete(TimeSpan.FromMilliseconds(42));
        exchange.RecordRequestHeaders(Request(("X-Trace", "abc")));

        // When
        var text = Text(FailureDiagnostics.Render(exchange));

        // Then
        text.Should().Contain("POST http://svc.test/api/user?email=a%40b.c")
            .And.Contain("X-Trace: abc")
            .And.Contain("{\"name\":\"x\"}")
            .And.Contain("400 Bad Request in 42 ms");
    }

    [Fact]
    public void Render_NoResponse_SaysSoAndShowsNoStatus()
    {
        // Given
        var exchange = Exchange();
        exchange.BeginRequest("GET", "http://svc.test/api/user", null);
        exchange.Complete(TimeSpan.FromMilliseconds(7));
        exchange.RecordRequestHeaders(Request());

        // When
        var text = Text(FailureDiagnostics.Render(exchange));

        // Then
        text.Should().Contain("none — the request failed after 7 ms").And.NotMatchRegex(@"\b[1-5]\d\d [A-Z]");
    }

    [Fact]
    public async Task Render_HeaderTheClientSendsByDefault_IsShownAndRepeatedInCurl()
    {
        // Given — a consumer's own client with a default header, which the test definition never names
        var http = new System.Net.Http.HttpClient(new ConfIT.UnitTest.Pipeline.StubHandler(new ConfIT.UnitTest.Pipeline.StubResponse()))
        {
            BaseAddress = new Uri("http://svc.test")
        };
        http.DefaultRequestHeaders.Add("X-Tenant", "acme");
        var exchange = Exchange();
        var api      = new TestApi { Request = new HttpTestRequest { Method = "GET", Path = "/api/user" }, Response = new HttpTestResponse() };

        // When
        using var response = await new TestHttpClient(http).Execute(api, exchange, timeout: null);
        var lines          = FailureDiagnostics.Render(exchange);

        // Then
        Text(lines).Should().Contain("X-Tenant: acme");
        lines.Single(line => line.Contains("curl -X")).Should().Contain("-H 'X-Tenant: acme'");
    }

    [Fact]
    public void Render_Curl_RepeatsMethodUrlHeadersAndBody()
    {
        // Given
        var exchange = Exchange();
        exchange.BeginRequest("POST", "http://svc.test/api/user", "{\"a\":1}");
        exchange.Complete(TimeSpan.Zero);
        exchange.RecordRequestHeaders(Request(("X-Trace", "abc")));

        // When
        var curl = FailureDiagnostics.Render(exchange).Single(line => line.Contains("curl -X"));

        // Then
        curl.Trim().Should().Be("curl -X 'POST' 'http://svc.test/api/user' -H 'X-Trace: abc' --data-raw '{\"a\":1}'");
    }

    [Fact]
    public void Render_BodyWithASingleQuote_StaysOneShellArgument()
    {
        // Given
        var exchange = Exchange();
        exchange.BeginRequest("POST", "http://svc.test/api/user", "{\"name\":\"O'Brien\"}");
        exchange.Complete(TimeSpan.Zero);
        exchange.RecordRequestHeaders(Request());

        // When
        var curl = FailureDiagnostics.Render(exchange).Single(line => line.Contains("curl -X"));

        // Then
        curl.Should().EndWith("--data-raw '{\"name\":\"O'\\''Brien\"}'");
    }

    [Fact]
    public void Render_ContentLengthAndHost_AreLeftOutOfCurlButShownInTheHeaders()
    {
        // Given
        var exchange = Exchange();
        exchange.BeginRequest("POST", "http://svc.test/api/user", "x");
        exchange.Complete(TimeSpan.Zero);
        var request = Request(("Host", "svc.test"));
        request.Content = new StringContent("x");
        request.Content.Headers.ContentLength = 1;          // HttpClient sets it while sending
        exchange.RecordRequestHeaders(request);

        // When
        var lines = FailureDiagnostics.Render(exchange);

        // Then
        Text(lines).Should().Contain("Content-Length: 1").And.Contain("Host: svc.test");
        lines.Single(line => line.Contains("curl -X")).Should().NotContain("Content-Length").And.NotContain("Host:");
    }

    [Fact]
    public void Render_SecretHeadersOnRequestAndResponse_AreMaskedEverywhereIncludingCurl()
    {
        // Given
        var exchange = Exchange(new HeaderRedactor(new[] { "X-Internal-Secret" }, "X-Api-Key"));
        exchange.BeginRequest("GET", "http://svc.test/api/user", null);
        var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation("Set-Cookie", "session=s3ssion");
        exchange.RecordResponse(response);
        exchange.Complete(TimeSpan.Zero);
        exchange.RecordRequestHeaders(Request(
            ("Authorization", "Bearer t0ps3cret"), ("Proxy-Authorization", "Basic p4ssword"), ("Cookie", "c=c00kie"),
            ("X-Api-Key", "k3y"), ("x-internal-secret", "abc-value"), ("Accept", "application/json")));

        // When
        var text = Text(FailureDiagnostics.Render(exchange));

        // Then
        text.Should().NotContain("t0ps3cret").And.NotContain("p4ssword").And.NotContain("c00kie")
            .And.NotContain("k3y").And.NotContain("abc-value").And.NotContain("s3ssion");
        text.Should().Contain("Authorization: ***").And.Contain("Proxy-Authorization: ***")
            .And.Contain("Cookie: ***").And.Contain("X-Api-Key: ***").And.Contain("x-internal-secret: ***")
            .And.Contain("Set-Cookie: ***").And.Contain("Accept: application/json");
        text.Should().Contain("-H 'Authorization: ***'").And.Contain("-H 'X-Api-Key: ***'");
    }
}
