using System.IO;
using ConfIT.Config;
using ConfIT.Reporting;

namespace ConfIT.UnitTest.Pipeline;

public class BootstrappedSuiteLifecycleTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private sealed class RecordingInfrastructure(List<string> events) : IDisposable
    {
        public void Dispose() => events.Add("infrastructure disposed");
    }

    private sealed class BrokenAuthProvider : IAuthTokenProvider
    {
        public string Token() => throw new InvalidOperationException("no token");
        public string HeaderKey() => throw new InvalidOperationException("no header");
    }

    private (BootstrappedSuite Suite, List<string> Events) Build(string? teardownYaml)
    {
        var events = new List<string>();
        var stub   = new StubHandler(request =>
        {
            events.Add($"request {request.Method} {request.Uri.AbsolutePath}");
            return Task.FromResult(new StubResponse(HttpStatusCode.OK, "{}"));
        });
        var client    = new TestHttpClient(new System.Net.Http.HttpClient(stub) { BaseAddress = new Uri("http://suite.test") });
        var collector = new TestResultCollector();
        var context   = new TestSuiteContext(client, new SuiteConfig(), ResultCollector: collector);

        SuiteHooks? hooks = null;
        if (teardownYaml is not null)
        {
            var path = Path.Combine(_folder.FullPath, "teardown.yaml");
            File.WriteAllText(path, teardownYaml);
            hooks = SuiteHooks.Load(new HooksConfig { Teardown = path });
        }

        return (new BootstrappedSuite(context, new RecordingInfrastructure(events), collector, hooks: hooks), events);
    }

    private const string CleanupStep = """
        Cleanup:
          api:
            request: { method: DELETE, path: /api/suite-user }
            response: { statusCode: 200, body: {} }
        """;

    [Fact]
    public void Dispose_TeardownHookConfigured_RunsItBeforeTheInfrastructureIsStopped()
    {
        // Given
        var (suite, events) = Build(CleanupStep);

        // When
        suite.Dispose();

        // Then
        events.Should().Equal("request DELETE /api/suite-user", "infrastructure disposed");
    }

    [Fact]
    public void Dispose_TeardownHookStepFails_DoesNotThrowAndStillStopsTheInfrastructure()
    {
        // Given — the hook expects 204, the stub answers 200
        var (suite, events) = Build(CleanupStep.Replace("statusCode: 200, body: {}", "statusCode: 204"));

        // When
        var act = suite.Dispose;

        // Then
        act.Should().NotThrow();
        events.Last().Should().Be("infrastructure disposed");
    }

    [Fact]
    public void Dispose_TeardownHookCannotRunAtAll_StillStopsTheInfrastructureAndDoesNotThrow()
    {
        // Given — an auth provider that throws, so the hook runner itself cannot be created
        var events    = new List<string>();
        var path      = Path.Combine(_folder.FullPath, "teardown.yaml");
        File.WriteAllText(path, CleanupStep);
        var hooks     = SuiteHooks.Load(new HooksConfig { Teardown = path });
        var collector = new TestResultCollector();
        var client    = new TestHttpClient(new System.Net.Http.HttpClient(new StubHandler(new StubResponse())), new BrokenAuthProvider());
        var suite     = new BootstrappedSuite(
            new TestSuiteContext(client, new SuiteConfig(), ResultCollector: collector),
            new RecordingInfrastructure(events), collector, hooks: hooks);

        // When
        var act = suite.Dispose;

        // Then
        act.Should().NotThrow();
        events.Should().Equal("infrastructure disposed");
    }

    [Fact]
    public void AbortStartup_TeardownHookConfigured_DisposesTheInfrastructureWithoutRunningIt()
    {
        // Given
        var (suite, events) = Build(CleanupStep);

        // When
        suite.AbortStartup();

        // Then
        events.Should().Equal("infrastructure disposed");
    }

    [Fact]
    public void Dispose_Twice_RunsTheTeardownHookOnce()
    {
        // Given
        var (suite, events) = Build(CleanupStep);

        // When
        suite.Dispose();
        suite.Dispose();

        // Then
        events.Count(entry => entry.StartsWith("request")).Should().Be(1);
    }

    [Fact]
    public void Dispose_NoHookConfigured_StopsOnlyTheInfrastructure()
    {
        // Given
        var (suite, events) = Build(null);

        // When
        suite.Dispose();

        // Then
        events.Should().Equal("infrastructure disposed");
    }

    [Fact]
    public void ForIntegration_SetupHookFileThatDoesNotExist_FailsNamingTheKeyAndTheFileBeforeAnythingStarts()
    {
        // Given
        var config = Path.Combine(_folder.FullPath, "suite.config.yaml");
        File.WriteAllText(config, """
            integration:
              default: local
              local:
                api:
                  url: http://localhost:1
                hooks:
                  setup: Hooks/nope.yaml
            """);

        // When
        var act = () => SuiteBootstrapper.ForIntegration(config);

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("'hooks.setup' names 'Hooks/nope.yaml', which does not exist*");
    }
}
