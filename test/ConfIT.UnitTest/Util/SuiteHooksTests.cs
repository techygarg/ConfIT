using System.IO;
using ConfIT.Config;
using ConfIT.Runner.Mock;
using ConfIT.UnitTest.Pipeline;
using ConfIT.UnitTest.Server.Http;

namespace ConfIT.UnitTest.Util;

public class SuiteHooksTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private string Write(string name, string yaml)
    {
        var path = Path.Combine(_folder.FullPath, name);
        File.WriteAllText(path, yaml);
        return path;
    }

    private static string Step(string name, string method, string path, int status, string extra = "") => $$"""
        {{name}}:
          {{extra}}
          api:
            request: { method: {{method}}, path: "{{path}}" }
            response: { statusCode: {{status}}, body: {} }
        """;

    private static TestSuiteContext ContextFor(StubHandler stub, string? mockUrl = null, TestFilter? filter = null)
    {
        var client = new TestHttpClient(new System.Net.Http.HttpClient(stub) { BaseAddress = new Uri("http://hooks.test") });
        var config = new SuiteConfig { MockServerUrl = mockUrl ?? string.Empty };
        return new TestSuiteContext(client, config, Filter: filter);
    }

    private static BoundHooks Hooks(string? setup, string? teardown, TestSuiteContext context) =>
        new(SuiteHooks.Load(new HooksConfig { Setup = setup, Teardown = teardown })!, context);

    // The hooks and the suite context a bootstrapper would run them in.
    private sealed record BoundHooks(SuiteHooks Hooks, TestSuiteContext Context)
    {
        public void RunSetup() => Hooks.RunSetup(Context);
        public void RunTeardown() => Hooks.RunTeardown(Context);
    }

    #region Loading

    [Fact]
    public void Load_NoHooksConfigured_ReturnsNull()
    {
        SuiteHooks.Load(null).Should().BeNull();
        SuiteHooks.Load(new HooksConfig()).Should().BeNull();
    }

    [Fact]
    public void Load_SetupFileThatDoesNotExist_NamesTheConfigKeyTheConfiguredPathAndWhereItLooked()
    {
        // When
        var act = () => SuiteHooks.Load(new HooksConfig { Setup = "Hooks/missing.yaml" });

        // Then
        act.Should().Throw<InvalidDataException>()
            .WithMessage("'hooks.setup' names 'Hooks/missing.yaml', which does not exist (looked in *missing.yaml)");
    }

    [Fact]
    public void Load_TeardownFileThatDoesNotExist_NamesTheTeardownKey()
    {
        var act = () => SuiteHooks.Load(new HooksConfig { Teardown = "gone.yaml" });
        act.Should().Throw<InvalidDataException>().WithMessage("'hooks.teardown' names 'gone.yaml'*");
    }

    [Fact]
    public void Load_StepWithoutAnApiBlock_NamesTheKeyTheFileAndTheStep()
    {
        // Given
        var path = Write("bad.yaml", "Create:\n  depends: []\n");

        // When
        var act = () => SuiteHooks.Load(new HooksConfig { Setup = path });

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("'hooks.setup' file '*bad.yaml': step 'Create' needs an 'api' block*");
    }

    [Fact]
    public void Load_StepDependingOnALaterStep_IsRejected()
    {
        // Given
        var path = Write("order.yaml", Step("First", "GET", "/a", 200, "depends: [Second]") + "\n" + Step("Second", "GET", "/b", 200));

        // When
        var act = () => SuiteHooks.Load(new HooksConfig { Setup = path });

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*'First'*defined after it*");
    }

    [Fact]
    public void Load_StepWithAnUnknownMatcherMode_IsRejectedNamingTheValue()
    {
        // Given
        var path = Write("mode.yaml", """
            Check:
              api:
                request: { method: GET, path: /a }
                response: { statusCode: 200, body: {}, matcher: { mode: loose } }
            """);

        // When
        var act = () => SuiteHooks.Load(new HooksConfig { Setup = path });

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*loose*");
    }

    #endregion

    #region Setup

    [Fact]
    public void RunSetup_Steps_RunInOrderBeforeAnythingElseAndSendTheirRequests()
    {
        // Given
        var stub  = new StubHandler(new StubResponse(HttpStatusCode.OK, "{}"));
        var hooks = Hooks(Write("setup.yaml", Step("One", "GET", "/one", 200, "") + "\n" + Step("Two", "GET", "/two", 200)), null, ContextFor(stub));

        // When
        hooks.RunSetup();

        // Then
        stub.Requests.Select(request => request.Uri.AbsolutePath).Should().Equal("/one", "/two");
    }

    [Fact]
    public void RunSetup_StepFails_StopsAtThatStepAndNamesTheKeyTheFileAndTheStep()
    {
        // Given — the service answers 500 where the second step expects 200
        var stub = new StubHandler(request => Task.FromResult(request.Uri.AbsolutePath == "/two"
            ? new StubResponse(HttpStatusCode.InternalServerError, "{}")
            : new StubResponse(HttpStatusCode.OK, "{}")));
        var file  = Write("setup.yaml", Step("One", "GET", "/one", 200) + "\n" + Step("Two", "GET", "/two", 200) + "\n" + Step("Three", "GET", "/three", 200));
        var hooks = Hooks(file, null, ContextFor(stub));

        // When
        var act = hooks.RunSetup;

        // Then
        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"hooks.setup step 'Two' in '{file}' failed: *Status code: expected 200*500*")
            .WithInnerException<ConfITAssertionException>();
        stub.Requests.Should().HaveCount(2);        // 'Three' never ran
    }

    [Fact]
    public void RunSetup_ExtractedVariable_IsAvailableToTheTeardownHook()
    {
        // Given — setup extracts a generated name, teardown deletes by it
        var stub = new StubHandler(new StubResponse(HttpStatusCode.OK, """{ "id": 42 }"""));
        var tag  = $"hook{Guid.NewGuid():N}";
        var setup = Write("setup.yaml", $$"""
            CreateSuiteUser:
              api:
                request: { method: POST, path: /api/user }
                response:
                  statusCode: 200
                  body: {}
                  extract:
                    {{tag}}: $.body.id
                  matcher: { mode: subset }
            """);
        var teardown = Write("teardown.yaml", Step("DeleteSuiteUser", "DELETE", $"/api/user/{{{{{tag}}}}}", 200));
        var hooks = Hooks(setup, teardown, ContextFor(stub));

        // When
        hooks.RunSetup();
        hooks.RunTeardown();

        // Then
        stub.Requests.Last().Uri.AbsolutePath.Should().Be("/api/user/42");
    }

    // Variable names are process-wide, so a setup step that extracts a value can run once per process: a second fixture
    // (a second test class with its own IClassFixture) fails its startup, and the docs tell the reader to share one.
    [Fact]
    public void RunSetup_ExtractingStepRunByASecondFixture_FailsStartupNamingTheStepAndTheCollision()
    {
        // Given
        var tag   = $"hook{Guid.NewGuid():N}";
        var setup = Write("setup.yaml", $$"""
            CreateSuiteUser:
              api:
                request: { method: POST, path: /api/user }
                response:
                  statusCode: 200
                  body: {}
                  extract:
                    {{tag}}: $.body.id
                  matcher: { mode: subset }
            """);
        var stub = new StubHandler(new StubResponse(HttpStatusCode.OK, """{ "id": 42 }"""));
        Hooks(setup, null, ContextFor(stub)).RunSetup();
        var secondFixture = Hooks(setup, null, ContextFor(stub));

        // When
        var act = secondFixture.RunSetup;

        // Then
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("hooks.setup step 'CreateSuiteUser' *").Which.Message.Should().Contain(tag);
    }

    [Fact]
    public void RunSetup_FilterThatWouldHideTheSteps_DoesNotApplyToThem()
    {
        // Given
        var stub  = new StubHandler(new StubResponse(HttpStatusCode.OK, "{}"));
        var hooks = Hooks(Write("setup.yaml", Step("One", "GET", "/one", 200)), null, ContextFor(stub, filter: TestFilter.CreateForTags("nothing")));

        // When
        hooks.RunSetup();

        // Then
        stub.CallCount.Should().Be(1);
    }

    [Fact]
    public void RunSetup_FromAThreadUnderASingleThreadedSynchronizationContext_DoesNotDeadlock()
    {
        // Given — the context a fixture constructor runs under: a continuation posted to it never runs while the thread
        // blocks. The service answers asynchronously, so the pipeline really does have to resume after an await.
        var stub = new StubHandler(async _ =>
        {
            await Task.Delay(20);
            return new StubResponse(HttpStatusCode.OK, "{}");
        });
        var hooks = Hooks(Write("setup.yaml", Step("One", "GET", "/one", 200)), null, ContextFor(stub));
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new NeverRunsContext());
            try { hooks.RunSetup(); }
            catch (Exception exception) { failure = exception; }
        });

        // When
        thread.Start();

        // Then
        thread.Join(TimeSpan.FromSeconds(20)).Should().BeTrue("setup must not wait for a context that is blocked");
        failure.Should().BeNull();
        stub.CallCount.Should().Be(1);
    }

    private sealed class NeverRunsContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { /* dropped: this thread is blocked */ }
    }

    #endregion

    #region Teardown

    [Fact]
    public void RunTeardown_StepFails_DoesNotThrowAndLaterStepsStillRun()
    {
        // Given
        var stub = new StubHandler(request => Task.FromResult(request.Uri.AbsolutePath == "/one"
            ? new StubResponse(HttpStatusCode.InternalServerError, "{}")
            : new StubResponse(HttpStatusCode.OK, "{}")));
        var hooks = Hooks(null, Write("teardown.yaml", Step("One", "GET", "/one", 200) + "\n" + Step("Two", "GET", "/two", 200)), ContextFor(stub));

        // When
        var act = hooks.RunTeardown;

        // Then
        act.Should().NotThrow();
        stub.Requests.Select(request => request.Uri.AbsolutePath).Should().Equal("/one", "/two");
    }

    [Fact]
    public void RunTeardown_StepUsingAVariableNobodyExtracted_IsSkippedNotRun()
    {
        // Given
        var stub  = new StubHandler(new StubResponse(HttpStatusCode.OK, "{}"));
        var tag   = $"never{Guid.NewGuid():N}";
        var hooks = Hooks(null, Write("teardown.yaml", Step("Delete", "DELETE", $"/api/user/{{{{{tag}}}}}", 204)), ContextFor(stub));

        // When
        hooks.RunTeardown();

        // Then
        stub.CallCount.Should().Be(0);
    }

    #endregion

    #region The mock server's port

    [Fact]
    public void RunSetup_ComponentSuiteWithAMockServer_LeavesThePortFreeForTheFirstTest()
    {
        // Given
        var url   = $"http://localhost:{TestPort.GetFree()}";
        var stub  = new StubHandler(new StubResponse(HttpStatusCode.OK, "{}"));
        var hooks = Hooks(Write("setup.yaml", Step("One", "GET", "/one", 200)), null, ContextFor(stub, mockUrl: url));

        // When
        hooks.RunSetup();

        // Then — a test class constructing its own mock server on the same port starts without a bind error
        var act = () => new HttpMockServer(url, false).Dispose();
        act.Should().NotThrow();
    }

    #endregion
}
