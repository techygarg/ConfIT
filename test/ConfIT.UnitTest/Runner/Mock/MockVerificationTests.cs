using System.IO;
using System.Net.Http.Json;
using ConfIT.Runner.Mock;

namespace ConfIT.UnitTest.Runner.Mock;

/// <summary>Sequenced responses, call verification and strict mode, against a real WireMock server.</summary>
public class MockVerificationTests : IDisposable
{
    private readonly string         _url    = $"http://localhost:{TestPort.GetFree()}";
    private readonly HttpMockServer _server;
    private readonly HttpClient     _client;

    public MockVerificationTests()
    {
        _server = new HttpMockServer(_url, false);
        _client = new HttpClient { BaseAddress = new Uri(_url) };
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
    }

    #region Builders

    private static MockInteraction Stub(string method = "GET", string path = "/api/demo", int status = 200,
        JToken? body = null, CallVerification? verify = null, Dictionary<string, string>? query = null) => new()
    {
        Request  = new HttpTestRequest { Method = method, Path = path, Params = query },
        Response = new HttpTestResponse { StatusCode = status, Body = body },
        Verify   = verify
    };

    private static MockInteraction Sequence(string path, params (int Status, string? Body)[] entries) => new()
    {
        Request   = new HttpTestRequest { Method = "GET", Path = path },
        Responses = entries.Select(entry => new HttpTestResponse
        {
            StatusCode = entry.Status,
            Body       = entry.Body is null ? null : JToken.Parse(entry.Body)
        }).ToList()
    };

    private void Initialize(bool strict = false, params MockInteraction[] interactions) =>
        _server.Initialize(new TestMock { Interactions = interactions.ToList(), Strict = strict });

    // The server logs a call just after it writes the response, so the log can be a moment behind the test: wait as
    // AttemptRunner does. A check that holds returns as soon as the log is quiet; one that fails waits the whole time.
    private static readonly TimeSpan LogSettleTime = TimeSpan.FromMilliseconds(300);

    private async Task<IReadOnlyList<string>> Verify() => await _server.VerifyAsync(LogSettleTime);

    private static StringContent JsonContent(string json) => new(json, System.Text.Encoding.UTF8, "application/json");

    private async Task<string> Get(string path) => ((int)(await _client.GetAsync(path)).StatusCode).ToString();

    #endregion

    #region Sequenced responses

    [Fact]
    public async Task Initialize_ResponsesOf500Then200_ServesThemInOrderAndRepeatsTheLast()
    {
        // Given
        Initialize(interactions: Sequence("/api/demo", (500, null), (200, """{ "isValid": true }""")));

        // When
        var first  = await _client.GetAsync("/api/demo");
        var second = await _client.GetAsync("/api/demo");
        var third  = await _client.GetAsync("/api/demo");

        // Then
        first.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadAsStringAsync()).Should().Contain("isValid");
        third.StatusCode.Should().Be(HttpStatusCode.OK);
        (await third.Content.ReadAsStringAsync()).Should().Contain("isValid");
    }

    [Fact]
    public async Task Initialize_TwoSequencedInteractions_AdvanceIndependently()
    {
        // Given
        Initialize(interactions:
        [
            Sequence("/api/a", (201, null), (202, null)),
            Sequence("/api/b", (301, null), (302, null))
        ]);

        // When
        var calls = new[] { await Get("/api/a"), await Get("/api/a"), await Get("/api/b"), await Get("/api/a"), await Get("/api/b") };

        // Then
        calls.Should().Equal("201", "202", "301", "202", "302");
    }

    [Fact]
    public async Task Initialize_CalledAgainWithTheSameInteractions_RestartsTheSequence()
    {
        // Given
        var mock = new TestMock { Interactions = [Sequence("/api/demo", (500, null), (200, null))] };
        _server.Initialize(mock);
        await Get("/api/demo");
        await Get("/api/demo");

        // When — the next test starts
        _server.Initialize(mock);

        // Then
        (await Get("/api/demo")).Should().Be("500");
    }

    [Fact]
    public async Task Initialize_ResponseEntriesWithHeadersAndBodies_EachEntryKeepsItsOwn()
    {
        // Given
        var first  = new HttpTestResponse { StatusCode = 503, Headers = new() { ["Retry-After"] = "1" }, Body = JToken.Parse("""{ "error": "busy" }""") };
        var second = new HttpTestResponse { StatusCode = 200, Body = JToken.Parse("""{ "ok": true }""") };
        Initialize(interactions: new MockInteraction
        {
            Request   = new HttpTestRequest { Method = "GET", Path = "/api/demo" },
            Responses = [first, second]
        });

        // When
        var one = await _client.GetAsync("/api/demo");
        var two = await _client.GetAsync("/api/demo");

        // Then
        one.Headers.GetValues("Retry-After").Should().Equal("1");
        (await one.Content.ReadAsStringAsync()).Should().Contain("busy");
        two.Headers.Contains("Retry-After").Should().BeFalse();
        (await two.Content.ReadAsStringAsync()).Should().Contain("ok");
    }

    #endregion

    #region Call counts

    [Fact]
    public async Task VerifyAsync_ExactAndRangeCountsHold_ReturnsNoFailures()
    {
        // Given
        Initialize(interactions:
        [
            Stub(path: "/api/one", verify: new CallVerification { Count = 1 }),
            Stub(path: "/api/two", verify: new CallVerification { Min = 1, Max = 3 })
        ]);

        // When
        await Get("/api/one");
        await Get("/api/two");
        await Get("/api/two");

        // Then
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_CalledOnceWhereTwoAreExpected_NamesTheStubTheExpectedAndTheActualCount()
    {
        // Given
        Initialize(interactions: Stub(verify: new CallVerification { Count = 2 }));

        // When
        await Get("/api/demo");

        // Then
        (await Verify()).Should().Equal("Mock call count for GET /api/demo: expected 2 calls, got 1");
    }

    [Fact]
    public async Task VerifyAsync_ZeroExpectedAndNeverCalled_Passes()
    {
        Initialize(interactions: Stub(verify: new CallVerification { Count = 0 }));
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_ZeroExpectedAndCalledOnce_FailsWithActualOne()
    {
        // Given
        Initialize(interactions: Stub(verify: new CallVerification { Count = 0 }));

        // When
        await Get("/api/demo");

        // Then
        (await Verify()).Should().Equal("Mock call count for GET /api/demo: expected no calls, got 1");
    }

    [Fact]
    public async Task VerifyAsync_FourCallsWhereOneToThreeAreAllowed_StatesTheRangeAndTheActualCount()
    {
        // Given
        Initialize(interactions: Stub(verify: new CallVerification { Min = 1, Max = 3 }));

        // When
        for (var call = 0; call < 4; call++) await Get("/api/demo");

        // Then
        (await Verify()).Should().Equal("Mock call count for GET /api/demo: expected 1 to 3 calls, got 4");
    }

    [Fact]
    public async Task VerifyAsync_MinimumOnly_SaysAtLeast()
    {
        Initialize(interactions: Stub(verify: new CallVerification { Min = 2 }));
        await Get("/api/demo");
        (await Verify()).Should().Equal("Mock call count for GET /api/demo: expected at least 2 calls, got 1");
    }

    [Fact]
    public async Task VerifyAsync_MaximumOnly_SaysAtMostWithASingularCall()
    {
        Initialize(interactions: Stub(verify: new CallVerification { Max = 1 }));
        await Get("/api/demo");
        await Get("/api/demo");
        (await Verify()).Should().Equal("Mock call count for GET /api/demo: expected at most 1 call, got 2");
    }

    [Fact]
    public async Task VerifyAsync_StubMatchingQueryParams_NamesThemInTheStubDescription()
    {
        // Given
        Initialize(interactions: Stub(query: new() { ["email"] = "a@b.c" }, verify: new CallVerification { Count = 1 }));

        // When — nothing calls it
        var failures = await Verify();

        // Then
        failures.Should().Equal("Mock call count for GET /api/demo?email=a@b.c: expected 1 call, got 0");
    }

    [Fact]
    public async Task VerifyAsync_CountRestrictedToABody_CountsOnlyTheCallsCarryingIt()
    {
        // Given — the stub answers any POST body; the verification counts those carrying a@b.c
        Initialize(interactions: Stub("POST", verify: new CallVerification { Count = 2, Body = JToken.Parse("""{ "email": "a@b.c" }""") }));

        // When
        await _client.PostAsJsonAsync("/api/demo", new { email = "a@b.c" });
        await _client.PostAsJsonAsync("/api/demo", new { email = "other@b.c" });

        // Then
        (await Verify()).Should().Equal(
            """Mock call count for POST /api/demo: expected 2 calls matching body {"email":"a@b.c"}, got 1""");
    }

    [Fact]
    public async Task VerifyAsync_CountRestrictedToABodyWithAnIsoDate_CountsTheCallCarryingIt()
    {
        // Given — the expected date is read as text, the way every test file is
        Initialize(interactions: Stub("POST", verify: new CallVerification
        {
            Count = 1, Body = JsonText.Parse("""{ "at": "2026-01-15T10:30:00Z" }""")
        }));

        // When
        await _client.PostAsync("/api/demo", JsonContent("""{"at":"2026-01-15T10:30:00Z"}"""));

        // Then
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task Initialize_StubRequestBodyWithAnIsoDate_MatchesTheCallCarryingIt()
    {
        // Given
        Initialize(interactions: new MockInteraction
        {
            Request  = new HttpTestRequest { Method = "POST", Path = "/api/demo", Body = JsonText.Parse("""{ "at": "2026-01-15T10:30:00Z" }""") },
            Response = new HttpTestResponse { StatusCode = 201 }
        });

        // When
        var response = await _client.PostAsync("/api/demo", JsonContent("""{"at":"2026-01-15T10:30:00Z"}"""));

        // Then
        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task VerifyAsync_CountRestrictedToAHeader_CountsOnlyTheCallsCarryingIt()
    {
        // Given
        Initialize(interactions: Stub(verify: new CallVerification { Count = 1, Headers = new() { ["X-Tenant"] = "blue" } }));

        // When
        await _client.GetAsync("/api/demo");
        using var tagged = new HttpRequestMessage(HttpMethod.Get, "/api/demo");
        tagged.Headers.Add("x-tenant", "blue");
        await _client.SendAsync(tagged);

        // Then — the plain call matched the stub but is not counted
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_CallToAnotherPath_IsNotCountedForTheStub()
    {
        // Given
        Initialize(interactions: [Stub(path: "/api/demo", verify: new CallVerification { Count = 1 }), Stub(path: "/api/other")]);

        // When
        await Get("/api/other");
        await Get("/api/other");

        // Then
        (await Verify()).Should().Equal("Mock call count for GET /api/demo: expected 1 call, got 0");
    }

    [Fact]
    public async Task VerifyAsync_StubWithoutVerify_IsNeverChecked()
    {
        Initialize(interactions: Stub());
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_SequencedInteractionWithCount_CountsEveryEntryServed()
    {
        // Given
        var sequence    = Sequence("/api/demo", (500, null), (200, null));
        sequence.Verify = new CallVerification { Count = 2 };
        Initialize(interactions: sequence);

        // When
        await Get("/api/demo");
        await Get("/api/demo");

        // Then
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_AfterInitializeAgain_CountsStartAtZero()
    {
        // Given
        var mock = new TestMock { Interactions = [Stub(verify: new CallVerification { Count = 1 })] };
        _server.Initialize(mock);
        await Get("/api/demo");

        // When — the next test, the same definition, no call yet
        _server.Initialize(mock);

        // Then
        (await Verify()).Should().Equal("Mock call count for GET /api/demo: expected 1 call, got 0");
    }

    [Fact]
    public async Task VerifyAsync_CallLoggedJustAfterTheFirstCheck_IsFoundWithinTheSettleTime()
    {
        // Given — the call arrives 100 ms after verification started looking
        Initialize(interactions: Stub(verify: new CallVerification { Count = 1 }));
        var late = Task.Run(async () => { await Task.Delay(100); await Get("/api/demo"); });

        // When
        var failures = await _server.VerifyAsync(TimeSpan.FromSeconds(3));
        await late;

        // Then
        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_StrictAndAnUnmatchedCallArrivesAfterAPassingCheck_ReportsIt()
    {
        // Given — VerifyAsync reads the log once before it first waits, so that read is clean and the call lands after
        // it, as a call logged late does
        Initialize(strict: true, Stub());
        var verifying = _server.VerifyAsync(TimeSpan.FromSeconds(3));   // the call must land inside it, however busy the machine is
        await Get("/api/other");

        // When
        var failures = await verifying;

        // Then
        failures.Should().ContainSingle().Which.Should().StartWith("Unmatched outbound request: GET /api/other");
    }

    [Fact]
    public async Task VerifyAsync_CountZeroAndTheCallArrivesAfterAPassingCheck_FailsWithActualOne()
    {
        // Given
        Initialize(interactions: Stub(verify: new CallVerification { Count = 0 }));
        var verifying = _server.VerifyAsync(TimeSpan.FromSeconds(3));   // its first, clean read happens here; the call must land inside the wait
        await Get("/api/demo");

        // When
        var failures = await verifying;

        // Then
        failures.Should().ContainSingle().Which.Should().Contain("got 1");
    }

    #endregion

    #region Strict mode

    [Fact]
    public async Task VerifyAsync_StrictAndACallMatchesNoStub_ListsItAndNamesTheClosestStub()
    {
        // Given
        Initialize(strict: true, interactions: Stub(path: "/api/demo"));

        // When — same method, a path no stub accepts
        await Get("/api/other?x=1");

        // Then
        var failures = await Verify();
        failures.Should().ContainSingle().Which.Should().StartWith("Unmatched outbound request: GET /api/other?x=1 — closest stub: GET /api/demo");
    }

    [Fact]
    public async Task VerifyAsync_StrictAndEveryCallMatches_Passes()
    {
        Initialize(strict: true, interactions: Stub(path: "/api/demo"));
        await Get("/api/demo");
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_StrictAndAStubWasNeverCalled_IsNotAFailure()
    {
        Initialize(strict: true, interactions: [Stub(path: "/api/demo"), Stub(path: "/api/never")]);
        await Get("/api/demo");
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_StrictAndTheSameUnmatchedCallThreeTimes_IsOneFailureWithTheCount()
    {
        // Given
        Initialize(strict: true, interactions: Stub(path: "/api/demo"));

        // When
        for (var call = 0; call < 3; call++) await Get("/api/other");

        // Then
        (await Verify()).Should().ContainSingle().Which.Should().StartWith("Unmatched outbound request (3 calls): GET /api/other");
    }

    [Fact]
    public async Task VerifyAsync_StrictWithNoStubsAtAll_SaysNoStubsAreRegistered()
    {
        // Given
        Initialize(strict: true);

        // When
        await Get("/api/anything");

        // Then
        (await Verify()).Should().Equal("Unmatched outbound request: GET /api/anything — no stubs are registered");
    }

    [Fact]
    public async Task VerifyAsync_NotStrictAndACallMatchesNoStub_IsNotAFailure()
    {
        Initialize(strict: false, interactions: Stub(path: "/api/demo"));
        await Get("/api/other");
        (await Verify()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_StrictAndEachOfThreeStubsVerifiedOnce_PassesWhenEachIsCalledOnce()
    {
        // Given
        var once = () => new CallVerification { Count = 1 };
        Initialize(strict: true, interactions: [Stub(path: "/a", verify: once()), Stub("POST", "/b", verify: once()), Stub(path: "/c", verify: once())]);

        // When
        await Get("/a");
        await _client.PostAsJsonAsync("/b", new { });
        await Get("/c");

        // Then
        (await Verify()).Should().BeEmpty();
    }

    #endregion

    #region Definition errors

    [Fact]
    public void Initialize_InteractionWithBothResponseAndResponses_NamesTheInteraction()
    {
        // Given
        var interaction       = Stub();
        interaction.Responses = [new HttpTestResponse { StatusCode = 200 }];

        // When
        var act = () => Initialize(interactions: [Stub(path: "/ok"), interaction]);

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("mock.interactions[1] (GET /api/demo): has both 'response' and 'responses'*");
    }

    [Fact]
    public void Initialize_EmptyResponsesList_NamesTheInteraction()
    {
        var interaction = new MockInteraction { Request = new HttpTestRequest { Method = "GET", Path = "/api/demo" }, Responses = [] };
        var act = () => Initialize(interactions: interaction);
        act.Should().Throw<InvalidDataException>().WithMessage("mock.interactions[0] (GET /api/demo): 'responses' is empty*");
    }

    [Fact]
    public void Initialize_VerifyOnAnInteractionWithNoResponse_NamesTheInteraction()
    {
        var interaction = new MockInteraction
        {
            Request = new HttpTestRequest { Method = "GET", Path = "/api/demo" },
            Verify  = new CallVerification { Count = 1 }
        };
        var act = () => Initialize(interactions: interaction);
        act.Should().Throw<InvalidDataException>().WithMessage("mock.interactions[0] (GET /api/demo): 'verify' needs a 'response' or 'responses'*");
    }

    [Theory]
    [InlineData(null, null, null, "verify needs 'count', or 'min' and/or 'max'")]
    [InlineData(1, 1, null, "verify 'count' cannot be combined with 'min' or 'max'")]
    [InlineData(1, null, 2, "verify 'count' cannot be combined with 'min' or 'max'")]
    [InlineData(-1, null, null, "verify.count must be 0 or more, got -1")]
    [InlineData(null, -2, null, "verify.min must be 0 or more, got -2")]
    [InlineData(null, 4, 2, "verify.min (4) is larger than verify.max (2)")]
    public void Initialize_VerifyCountsMissingConflictingOrNegative_NamesTheInteractionAndTheProblem(int? count, int? min, int? max, string problem)
    {
        // When
        var act = () => Initialize(interactions: Stub(verify: new CallVerification { Count = count, Min = min, Max = max }));

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage($"mock.interactions[0] (GET /api/demo): {problem}");
    }

    [Fact]
    public void Initialize_InteractionWithNeitherResponseNorVerify_IsSkippedAsBefore()
    {
        var interaction = new MockInteraction { Request = new HttpTestRequest { Method = "GET", Path = "/api/demo" } };
        var act = () => Initialize(interactions: interaction);
        act.Should().NotThrow();
    }

    #endregion
}
