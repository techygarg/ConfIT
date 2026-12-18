using ConfIT.Config;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>A consumer subclass that overrides <c>Verify</c> keeps compiling and keeps being called.</summary>
public class VerifyOverrideTests
{
    private sealed class CountingTest(TestSuiteContext context) : BaseTest(context)
    {
        public int VerifyCalls { get; private set; }
        public int SaveCalls { get; private set; }

        protected override void SaveApiResponse(string apiResponseFolder, string testName, JToken response)
        {
            SaveCalls++;
            base.SaveApiResponse(apiResponseFolder, testName, response);
        }

        protected override void Verify(
            HttpResponseMessage response, JToken actualResponseBody, JToken expectedResponseBody, TestApi testApi)
        {
            VerifyCalls++;
            base.Verify(response, actualResponseBody, expectedResponseBody, testApi);
        }

        public Task Run(string name, JToken test) => Execute(name, test);

        public override void Dispose() => base.Dispose();
    }

    private static (CountingTest Test, StubHandler Stub) Build(HttpStatusCode status)
    {
        var stub   = new StubHandler(new StubResponse(status, """{ "name": "alice" }"""));
        var client = new TestHttpClient(new System.Net.Http.HttpClient(stub) { BaseAddress = new Uri("http://override.test") });
        return (new CountingTest(new TestSuiteContext(client, new SuiteConfig())), stub);
    }

    private static JToken Definition(int statusCode) => JToken.Parse($$"""
        { "api": { "request": { "method": "GET", "path": "/api/thing" },
                   "response": { "statusCode": {{statusCode}}, "body": { "name": "alice" } } } }
        """);

    [Fact]
    public async Task Execute_OverriddenVerifyCallsBase_IsCalledAndThePassingResponsePasses()
    {
        // Given
        var (test, _) = Build(HttpStatusCode.OK);

        // When
        await test.Run($"Override_{Guid.NewGuid():N}", Definition(200));

        // Then
        test.VerifyCalls.Should().Be(1);
        test.SaveCalls.Should().Be(1);      // an override with the existing signature compiles and is still called
    }

    [Fact]
    public async Task Execute_OverriddenVerifyCallsBase_StillThrowsTheAssertionExceptionForAFailure()
    {
        // Given
        var (test, _) = Build(HttpStatusCode.OK);

        // When
        var act = () => test.Run($"Override_{Guid.NewGuid():N}", Definition(201));

        // Then
        await act.Should().ThrowAsync<ConfITAssertionException>().WithMessage("*Status code*201*200*");
        test.VerifyCalls.Should().Be(1);
    }
}
