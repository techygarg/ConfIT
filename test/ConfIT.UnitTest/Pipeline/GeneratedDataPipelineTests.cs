using System.Globalization;
using Newtonsoft.Json;

namespace ConfIT.UnitTest.Pipeline;

public class GeneratedDataPipelineTests
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(5);

    private static PipelineHarness Ok() => new(new StubResponse(HttpStatusCode.OK, "{}"));

    private static PipelineHarness Echo() =>
        new(request => Task.FromResult(new StubResponse(HttpStatusCode.OK, request.Body ?? "{}")));

    // Read as sent: Newtonsoft would otherwise turn an ISO time string into a local-time Date token.
    private static JObject SentBody(PipelineHarness harness, int index = 0)
    {
        using var reader = new JsonTextReader(new StringReader(harness.Requests[index].Body!))
        {
            DateParseHandling = DateParseHandling.None
        };
        return JObject.Load(reader);
    }

    #region Generators on the wire

    private const string GeneratorsInBody = """
        CreateThing:
          api:
            request:
              method: POST
              path: /api/things
              body:
                first: "{{$uuid}}"
                second: "{{$uuid}}"
                wholeInt: "{{$randomInt(1,5)}}"
                embeddedInt: "n-{{$randomInt(1,5)}}"
                epoch: "{{$timestamp}}"
                letters: "{{$randomString(8)}}"
                email: "{{$randomEmail}}"
                tomorrow: "{{$now(+1d)}}"
                today: "{{$now}}"
            response:
              statusCode: 200
              body: {}
        """;

    [Fact]
    public async Task Run_GeneratorsInTheBody_SendsFreshValuesOfTheRightTypes()
    {
        // Given
        using var harness = Ok();

        // When
        var outcome = await harness.Run(GeneratorsInBody);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var sent = SentBody(harness);
        Guid.TryParse(sent["first"]!.Value<string>(), out _).Should().BeTrue();
        Guid.TryParse(sent["second"]!.Value<string>(), out _).Should().BeTrue();
        sent["first"]!.Value<string>().Should().NotBe(sent["second"]!.Value<string>());
        sent["wholeInt"]!.Type.Should().Be(JTokenType.Integer);
        sent["wholeInt"]!.Value<int>().Should().BeInRange(1, 5);
        sent["embeddedInt"]!.Type.Should().Be(JTokenType.String);
        sent["embeddedInt"]!.Value<string>().Should().MatchRegex("^n-[1-5]$");
        sent["epoch"]!.Type.Should().Be(JTokenType.Integer);
        sent["epoch"]!.Value<long>().Should().BeCloseTo(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 5);
        sent["letters"]!.Value<string>().Should().MatchRegex("^[A-Za-z0-9]{8}$");
        sent["email"]!.Value<string>().Should().EndWith("@example.com");
    }

    [Fact]
    public async Task Run_NowAndNowPlusOneDay_AreTwentyFourHoursApart()
    {
        // Given
        using var harness = Ok();

        // When
        var outcome = await harness.Run(GeneratorsInBody);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var sent  = SentBody(harness);
        var today = DateTimeOffset.Parse(sent["today"]!.Value<string>()!, CultureInfo.InvariantCulture);
        var later = DateTimeOffset.Parse(sent["tomorrow"]!.Value<string>()!, CultureInfo.InvariantCulture);
        today.Should().BeCloseTo(DateTimeOffset.UtcNow, Tolerance);
        (later - today).Should().BeCloseTo(TimeSpan.FromHours(24), Tolerance);
    }

    [Fact]
    public async Task Run_GeneratorsInPathParamsAndHeaders_AreInjectedThere()
    {
        // Given
        const string definition = """
            Lookup:
              api:
                request:
                  method: GET
                  path: /api/things/{{$uuid}}
                  params:
                    q: "{{$randomString(6)}}"
                  headers:
                    X-Trace: "{{$uuid}}"
                response:
                  statusCode: 200
                  body: {}
            """;
        using var harness = Ok();

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var request = harness.Requests.Single();
        request.Uri.AbsolutePath.Should().MatchRegex("^/api/things/[0-9a-f-]{36}$");
        request.Uri.Query.Should().MatchRegex("^\\?q=[A-Za-z0-9]{6}$");
        Guid.TryParse(request.Headers["X-Trace"], out _).Should().BeTrue();
    }

    #endregion

    #region Test vars

    private const string EchoWithVar = """
        CreateUser:
          vars:
            email: "{{$randomEmail}}"
          api:
            request:
              method: POST
              path: /api/user
              body:
                email: "{{email}}"
            response:
              statusCode: 200
              body:
                email: "{{email}}"
        """;

    [Fact]
    public async Task Run_VarUsedInRequestAndExpectation_BothCarryTheSameGeneratedValue()
    {
        // Given
        using var harness = Echo();

        // When
        var outcome = await harness.Run(EchoWithVar);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        SentBody(harness)["email"]!.Value<string>().Should().EndWith("@example.com");
    }

    [Fact]
    public async Task Run_GeneratorUsedDirectlyInRequestAndExpectation_TheTwoValuesDiffer()
    {
        // Given
        const string definition = """
            CreateUser:
              api:
                request:
                  method: POST
                  path: /api/user
                  body:
                    email: "{{$randomEmail}}"
                response:
                  statusCode: 200
                  body:
                    email: "{{$randomEmail}}"
            """;
        using var harness = Echo();

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Passed.Should().BeFalse("every occurrence of a generator is evaluated afresh");
    }

    [Fact]
    public async Task Run_VarsDeclaredInOrder_LaterVarBuildsOnTheEarlierOne()
    {
        // Given
        const string definition = """
            CreateThing:
              vars:
                a: "{{$uuid}}"
                b: "id-{{a}}"
              api:
                request:
                  method: POST
                  path: /api/things
                  body:
                    a: "{{a}}"
                    b: "{{b}}"
                response:
                  statusCode: 200
                  body: {}
            """;
        using var harness = Ok();

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var sent = SentBody(harness);
        sent["b"]!.Value<string>().Should().Be("id-" + sent["a"]!.Value<string>());
    }

    [Fact]
    public async Task Run_LaterTestReferencesAnEarlierTestsVar_ReceivesTheSameValue()
    {
        // Given
        using var harness = Ok();
        var first = await harness.Run(EchoWithVarWithoutExpectation);

        var second = $$$"""
            ReadUser:
              api:
                request:
                  method: POST
                  path: /api/user
                  body:
                    email: "{{{{{first.TestName}}}.email}}"
                response:
                  statusCode: 200
                  body: {}
            """;

        // When
        var outcome = await harness.Run(second);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        SentBody(harness, 1)["email"]!.Value<string>().Should().Be(SentBody(harness, 0)["email"]!.Value<string>());
    }

    private const string EchoWithVarWithoutExpectation = """
        CreateUser:
          vars:
            email: "{{$randomEmail}}"
          api:
            request:
              method: POST
              path: /api/user
              body:
                email: "{{email}}"
            response:
              statusCode: 200
              body: {}
        """;

    [Fact]
    public async Task Run_TestFailsAfterItsVarsWereEvaluated_TheVarsRemainAvailable()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.InternalServerError, "{}"));

        // When
        var outcome = await harness.Run(EchoWithVarWithoutExpectation);

        // Then
        outcome.Passed.Should().BeFalse();
        outcome.Extracted("email").Value<string>().Should().EndWith("@example.com");
    }

    [Fact]
    public async Task Run_VarNamedLikeAnotherTestsExtractedVariable_TheOwnVarWins()
    {
        // Given
        var shared = $"shared{Guid.NewGuid():N}";
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, """{ "id": 7 }"""));
        var extracting = $$$"""
            Extracting:
              api:
                request:
                  method: GET
                  path: /api/things
                response:
                  statusCode: 200
                  body:
                    id: 7
                  extract:
                    {{{shared}}}: $.body.id
            """;
        var declaring = $$$"""
            Declaring:
              vars:
                {{{shared}}}: mine
              api:
                request:
                  method: POST
                  path: /api/things
                  body:
                    value: "{{{{{shared}}}}}"
                response:
                  statusCode: 200
                  body:
                    id: 7
            """;
        (await harness.Run(extracting)).Passed.Should().BeTrue();

        // When
        var outcome = await harness.Run(declaring);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        SentBody(harness, 1)["value"]!.Value<string>().Should().Be("mine");
    }

    #endregion

    #region Errors

    [Fact]
    public async Task Run_VarAlsoExtractedByTheTest_FailsWithTheCollisionErrorBeforeSending()
    {
        // Given
        const string definition = """
            CreateUser:
              vars:
                userId: "{{$uuid}}"
              api:
                request:
                  method: POST
                  path: /api/user
                response:
                  statusCode: 200
                  body: {}
                  extract:
                    userId: $.body.id
            """;
        using var harness = Ok();

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Exception.Should().BeOfType<VariableCollisionException>();
        outcome.Message.Should().Contain("'userId'");
        harness.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData("{{$uuidd}}", "'$uuidd'")]
    [InlineData("{{$randomInt(5,1)}}", "exceeds the maximum")]
    [InlineData("{{$randomString(0)}}", "positive integer")]
    [InlineData("{{$randomInt(a,b)}}", "must be integers")]
    public async Task Run_UnknownGeneratorOrMalformedArgument_FailsNamingTheProblemAndSendsNothing(string value, string expectedFragment)
    {
        // Given
        var definition = $$"""
            CreateThing:
              api:
                request:
                  method: POST
                  path: /api/things
                  body:
                    value: "{{value}}"
                response:
                  statusCode: 200
                  body: {}
            """;
        using var harness = Ok();

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Exception.Should().BeOfType<InvalidGeneratorException>();
        outcome.Message.Should().Contain(expectedFragment);
        harness.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Run_VarReferencingAnUndefinedVariable_FailsWithTheUndefinedVariableError()
    {
        // Given
        var missing = $"nope{Guid.NewGuid():N}";
        var definition = $$$"""
            CreateThing:
              vars:
                x: "{{{{{missing}}}}}"
              api:
                request:
                  method: GET
                  path: /api/things
                response:
                  statusCode: 200
                  body: {}
            """;
        using var harness = Ok();

        // When
        var outcome = await harness.Run(definition);

        // Then
        outcome.Exception.Should().BeOfType<UndefinedVariableException>();
        outcome.Message.Should().Contain($"'{missing}'");
        harness.CallCount.Should().Be(0);
    }

    #endregion
}

/// <summary>
///     <c>$runId</c> reads the <c>CONFIT_RUN_ID</c> environment variable, which another test class changes; sharing
///     its collection keeps the two occurrences inside one test from straddling that change.
/// </summary>
[Collection("RunIdEnvironment")]
public class RunIdPipelineTests
{
    private const string RunIdTwice = """
        CreateThing:
          api:
            request:
              method: POST
              path: /api/things
              body:
                first: "{{$runId}}"
                second: "{{$runId}}"
            response:
              statusCode: 200
              body: {}
        """;

    [Fact]
    public async Task Run_RunIdTwiceInOneTest_ResolvesToTheSameValue()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, "{}"));

        // When
        var outcome = await harness.Run(RunIdTwice);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var sent = JObject.Parse(harness.Requests.Single().Body!);
        sent["first"]!.Value<string>().Should().NotBeNullOrEmpty().And.Be(sent["second"]!.Value<string>());
    }

    [Fact]
    public async Task Run_RunIdInTwoDifferentTests_ResolvesToTheSameValue()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, "{}"));

        // When
        var one = await harness.Run(RunIdTwice);
        var two = await harness.Run(RunIdTwice);

        // Then
        one.Passed.Should().BeTrue(one.Message);
        two.Passed.Should().BeTrue(two.Message);
        JObject.Parse(harness.Requests[0].Body!)["first"]!.Value<string>()
            .Should().Be(JObject.Parse(harness.Requests[1].Body!)["first"]!.Value<string>());
    }
}
