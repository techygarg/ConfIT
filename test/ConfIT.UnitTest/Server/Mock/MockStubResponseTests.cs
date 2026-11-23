using System.Diagnostics;
using System.IO;
using ConfIT.Runner.Mock;
using ConfIT.UnitTest.Server.Http;

namespace ConfIT.UnitTest.Server.Mock;

/// <summary>Delays, faults and text or XML bodies of a mock response, against a real WireMock server.</summary>
public class MockStubResponseTests : IDisposable
{
    private readonly string         _url = $"http://localhost:{TestPort.GetFree()}";
    private readonly HttpMockServer _server;
    private readonly HttpClient     _client;

    public MockStubResponseTests()
    {
        _server = new HttpMockServer(_url, false);
        _client = new HttpClient { BaseAddress = new Uri(_url) };
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
    }

    private static MockInteraction Stub(HttpTestResponse response, CallVerification? verify = null, string path = "/api/demo") => new()
    {
        Request  = new HttpTestRequest { Method = "GET", Path = path },
        Response = response,
        Verify   = verify
    };

    private static MockInteraction Sequence(params HttpTestResponse[] entries) => new()
    {
        Request   = new HttpTestRequest { Method = "GET", Path = "/api/demo" },
        Responses = entries.ToList()
    };

    private void Initialize(params MockInteraction[] interactions) =>
        _server.Initialize(new TestMock { Interactions = interactions.ToList() });

    private static HttpTestResponse Ok(JToken? body = null) => new() { StatusCode = 200, Body = body };

    #region Delays

    [Fact]
    public async Task Initialize_DelayMs_TheResponseReachesTheCallerNoSoonerThanTheDelay()
    {
        // Given
        Initialize(Stub(new HttpTestResponse { StatusCode = 200, DelayMs = 300 }));
        var clock = Stopwatch.StartNew();

        // When
        var response = await _client.GetAsync("/api/demo");

        // Then
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        clock.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Initialize_ZeroOrNoDelay_AddsNoDelay()
    {
        Initialize(Stub(new HttpTestResponse { StatusCode = 200, DelayMs = 0 }));
        var clock = Stopwatch.StartNew();
        await _client.GetAsync("/api/demo");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Initialize_SlowThenFastSequence_TheFirstCallTimesOutAndTheSecondAnswers()
    {
        // Given — a client that gives up after 500 ms
        Initialize(Sequence(new HttpTestResponse { StatusCode = 200, DelayMs = 1500 }, Ok(JToken.Parse("""{ "ok": true }"""))));
        using var impatient = new HttpClient { BaseAddress = new Uri(_url), Timeout = TimeSpan.FromMilliseconds(500) };

        // When
        var first = () => impatient.GetAsync("/api/demo");
        await first.Should().ThrowAsync<TaskCanceledException>();
        var second = await impatient.GetAsync("/api/demo");

        // Then
        (await second.Content.ReadAsStringAsync()).Should().Contain("ok");
    }

    #endregion

    #region Faults

    [Fact]
    public async Task Initialize_EmptyResponseFault_TheCallFailsAtTheConnectionLevel()
    {
        // Given
        Initialize(Stub(new HttpTestResponse { Fault = "emptyResponse" }));

        // When
        var act = () => _client.GetAsync("/api/demo");

        // Then — a failed call, not a 200 with an empty body
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task Initialize_MalformedChunkFault_TheCallFailsPartWayThroughTheResponse()
    {
        // Given
        Initialize(Stub(new HttpTestResponse { Fault = "malformedChunk" }));

        // When — the connection is cut after the start of the response. Whether the reset reaches the client while it
        // reads the headers or while it reads the body depends on timing, so the call may fail at either point.
        var act = async () =>
        {
            using var response = await _client.GetAsync("/api/demo", HttpCompletionOption.ResponseHeadersRead);
            await response.Content.ReadAsStringAsync();
        };

        // Then
        var failure = (await act.Should().ThrowAsync<Exception>()).Which;
        failure.Should().Match(thrown => thrown is HttpRequestException || thrown is IOException);
    }

    [Fact]
    public async Task Initialize_FaultNameInAnotherCase_IsAccepted()
    {
        Initialize(Stub(new HttpTestResponse { Fault = "EmptyResponse" }));
        var act = () => _client.GetAsync("/api/demo");
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task Initialize_FaultyThenHealthySequence_TheFirstCallFailsAndTheSecondReceivesTheOk()
    {
        // Given
        Initialize(Sequence(new HttpTestResponse { Fault = "emptyResponse" }, Ok(JToken.Parse("""{ "isValid": true }"""))));

        // When
        var first  = () => _client.GetAsync("/api/demo");
        await first.Should().ThrowAsync<HttpRequestException>();
        var second = await _client.GetAsync("/api/demo");

        // Then
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadAsStringAsync()).Should().Contain("isValid");
    }

    [Fact]
    public async Task Initialize_FaultWithADelay_WaitsThenDropsTheConnection()
    {
        // Given
        Initialize(Stub(new HttpTestResponse { Fault = "emptyResponse", DelayMs = 300 }));
        var clock = Stopwatch.StartNew();

        // When
        var act = () => _client.GetAsync("/api/demo");

        // Then
        await act.Should().ThrowAsync<HttpRequestException>();
        clock.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task VerifyAsync_AFaultedCall_IsStillCountedAgainstItsStub()
    {
        // Given
        Initialize(Stub(new HttpTestResponse { Fault = "emptyResponse" }, new CallVerification { Count = 2 }));

        // When
        for (var call = 0; call < 2; call++)
            await _client.GetAsync("/api/demo").ContinueWith(_ => { });

        // Then — the server logs an aborted call just after the abort, hence the settle time
        (await _server.VerifyAsync(TimeSpan.FromSeconds(3))).Should().BeEmpty();
    }

    [Fact]
    public async Task Initialize_AfterAFault_TheNextTestsStubAnswersNormally()
    {
        // Given
        Initialize(Stub(new HttpTestResponse { Fault = "emptyResponse" }));
        await _client.GetAsync("/api/demo").ContinueWith(_ => { });

        // When — the next test
        Initialize(Stub(Ok(JToken.Parse("""{ "fine": true }"""))));

        // Then
        (await _client.GetAsync("/api/demo")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    #endregion

    #region Content type and text bodies

    [Fact]
    public async Task Initialize_TextBodyWithContentType_TheServiceReceivesThePlainTextWithThatType()
    {
        // Given
        Initialize(Stub(new HttpTestResponse { StatusCode = 200, BodyText = "OK", ContentType = "text/plain" }));

        // When
        var response = await _client.GetAsync("/api/demo");

        // Then — "OK", not a JSON-encoded "\"OK\""
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
        (await response.Content.ReadAsStringAsync()).Should().Be("OK");
    }

    [Fact]
    public async Task Initialize_XmlBodyWithContentType_TheServiceReceivesTheXmlWithThatType()
    {
        Initialize(Stub(new HttpTestResponse { StatusCode = 200, BodyText = "<user><id>7</id></user>", ContentType = "application/xml" }));

        var response = await _client.GetAsync("/api/demo");

        response.Content.Headers.ContentType!.MediaType.Should().Be("application/xml");
        (await response.Content.ReadAsStringAsync()).Should().Be("<user><id>7</id></user>");
    }

    [Fact]
    public async Task Initialize_JsonBodyWithNoContentType_IsStillServedAsJson()
    {
        Initialize(Stub(Ok(JToken.Parse("""{ "a": 1 }"""))));
        var response = await _client.GetAsync("/api/demo");
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
    }

    [Fact]
    public async Task Initialize_StubWhoseHeadersSetAContentType_ThatTypeIsKeptAndJsonIsNotApplied()
    {
        // Given — today's behaviour overwrote this header with JSON
        Initialize(Stub(new HttpTestResponse
        {
            StatusCode = 200, BodyText = "a,b\n1,2", Headers = new() { ["content-type"] = "text/csv" }
        }));

        // When
        var response = await _client.GetAsync("/api/demo");

        // Then
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        (await response.Content.ReadAsStringAsync()).Should().Be("a,b\n1,2");
    }

    [Fact]
    public async Task Initialize_TextBodyWithNoContentType_IsServedAsJsonLikeEveryStubThatSetsNone()
    {
        Initialize(Stub(new HttpTestResponse { StatusCode = 200, BodyText = "{ \"raw\": 1 }" }));
        var response = await _client.GetAsync("/api/demo");
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
    }

    #endregion

    #region Rejections

    [Theory]
    [InlineData(-1, null, null, null, null, "delayMs must be 0 or more, got -1")]
    [InlineData(null, "connectionReset", null, null, null, "fault 'connectionReset' is not supported; use emptyResponse or malformedChunk (a connection reset is not offered)")]
    [InlineData(null, null, """{ "a": 1 }""", "text", null, "has both 'body' and 'bodyText'; a stub returns one body")]
    [InlineData(null, "emptyResponse", """{ "a": 1 }""", null, null, "'fault' cannot be combined with 'body' or 'bodyText'; a faulted call has no body")]
    [InlineData(null, "malformedChunk", null, "text", null, "'fault' cannot be combined with 'body' or 'bodyText'; a faulted call has no body")]
    [InlineData(null, null, null, "text", "text/plain", "has both 'contentType' and a Content-Type header; use one")]
    public void Initialize_ImpossibleOrConflictingFields_NamesTheInteractionAndTheFields(
        int? delay, string? fault, string? body, string? bodyText, string? contentType, string problem)
    {
        // Given
        var response = new HttpTestResponse
        {
            StatusCode  = 200,
            DelayMs     = delay,
            Fault       = fault,
            Body        = body is null ? null : JToken.Parse(body),
            BodyText    = bodyText,
            ContentType = contentType,
            Headers     = problem.Contains("Content-Type header") ? new() { ["Content-Type"] = "text/csv" } : null
        };

        // When
        var act = () => Initialize(Stub(response));

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage($"mock.interactions[0] (GET /api/demo): {problem}");
    }

    [Fact]
    public void Initialize_ImpossibleFieldInASequenceEntry_NamesTheEntry()
    {
        var act = () => Initialize(Sequence(Ok(), new HttpTestResponse { StatusCode = 200, DelayMs = -5 }));
        act.Should().Throw<InvalidDataException>().WithMessage("mock.interactions[0] (GET /api/demo) responses[1]: delayMs must be 0 or more, got -5");
    }

    [Fact]
    public void RejectMockOnlyFields_ApiResponseWithAnyOfThem_NamesTheTestAndTheField()
    {
        foreach (var (response, field) in new[]
                 {
                     (new HttpTestResponse { DelayMs = 10 }, "delayMs"),
                     (new HttpTestResponse { Fault = "emptyResponse" }, "fault"),
                     (new HttpTestResponse { ContentType = "text/plain" }, "contentType")
                 })
        {
            var act = () => MockResponseRules.RejectMockOnlyFields(response, "MyTest");
            act.Should().Throw<InvalidDataException>().WithMessage(
                $"MyTest: api.response.{field} applies to mock responses only; remove it from the test's own expectation");
        }
    }

    [Fact]
    public void RejectMockOnlyFields_ApiResponseWithBodyText_IsAllowedBecauseItMeansTheExpectedRawText()
    {
        var act = () => MockResponseRules.RejectMockOnlyFields(new HttpTestResponse { BodyText = "OK" }, "MyTest");
        act.Should().NotThrow();
    }

    #endregion
}
