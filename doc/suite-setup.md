# Suite Setup

There are three ways to wire a ConfIT test suite, ordered from least to most code: the bootstrapper, the adapter chain and manual wiring.


- **Bootstrapped (recommended)** — `SuiteBootstrapper` reads `suite.config.yaml` and returns a fully-wired, disposable suite in one call. Fixtures are 5–10 lines.
- **Adapter chain** — call `SuiteConfiguration.Load*` and run the `.ToSuiteConfig()`, `.ToTestFilter()`, `.ToAuthTokenProvider()` adapters manually. Use when you need control the bootstrapper doesn't expose.
- **Manual wiring** — construct `SuiteConfig`, `TestFilter`, and `TestSuiteInitializer` directly. Use for advanced scenarios or custom config sources.

All three give `BaseTest` the same kind of context, but only a bootstrapped suite runs `hooks:`; the other two ignore that block without an error.

> **Learn from the examples.** Most capabilities in these docs are demonstrated by a test in one of the three suites under [`example/`](../example) (component, AppLauncher and integration), and CI runs all of them. The C# extension points (custom matchers, processors, `BaseTest` overrides) are not. The examples are the quickest way to see a feature in use, and a passing example is proof that the library does what it shows.

---

## `suite.config.yaml`

Place `suite.config.yaml` in the test project root. It drives both component and integration suites.

#### Component suite — in-process mode

```yaml
component:
  startup:
    mode: in-process
    settings: appsettings.Tests.json
  api:
    url: http://localhost:5170
  mock:
    url: http://localhost:8888
    # enableLogs: true      # print every request WireMock receives, and whether it matched
  folders:
    response: responses
    requestBody: TestCase/Request     # where bodyFromFile reads request bodies
    responseBody: TestCase/Response   # where bodyFromFile reads expected bodies
  filter:
    strategy: tags
    envVariable: TEST_TAGS
```

#### Component suite — command mode

```yaml
component:
  startup:
    mode: command
    command: dotnet run --no-build --project ../../../../User.Api --launch-profile ComponentTest
    env:                                  # optional: added to the launched process's environment
      JustAnotherService__TimeoutMs: "1000"
    readiness:
      port: 5170
      timeoutSeconds: 60                  # default 30; intervalMs defaults to 500
  api:
    url: http://localhost:5170
  mock:
    url: http://localhost:8888
  folders:
    response: responses
  filter:
    strategy: tags
    envVariable: TEST_TAGS
```

#### Integration suite — multi-environment

```yaml
integration:
  default: local

  local:
    api:
      url: http://localhost:5170
    folders:
      response: ApiResponses
      requestBody: TestCase/Request
      responseBody: TestCase/Response
    filter:
      strategy: tags
      envVariable: TEST_TAGS

  qa:
    api:
      url: ${QA_API_URL}            # an absolute http(s) URL; checked when the config loads
    auth:
      type: bearer
      token: ${QA_API_TOKEN}
    folders:
      response: ApiResponses
      requestBody: TestCase/Request
      responseBody: TestCase/Response
    filter:
      strategy: tags
      envVariable: TEST_TAGS
```

#### Suite hooks

`hooks.setup` and `hooks.teardown` name DSL files of steps (written like tests: step name -> step) that run once per suite, in the `component:` section or an integration environment:

```yaml
integration:
  local:
    api:
      url: http://localhost:5170
    hooks:
      setup: Hooks/setup.yaml          # before the suite's first test
      teardown: Hooks/teardown.yaml    # when the suite is disposed
```

- **Setup** runs right after the suite is built (after `onStarted` for an in-process suite) and before the first test; **teardown** runs when the suite is disposed — after the last test, before the summary prints, while the service under test is still running. Both ignore the tag filter, and their steps appear in the summary as rows.
- **Variables** a hook step extracts go in the same store as any test's, so a teardown hook can delete what a setup hook created (`{{suiteUserId}}`).
- **A failed setup step stops the suite from starting**: the error names `hooks.setup`, the file and the step, and whatever the bootstrap had already started (the in-process host, the launched application) is stopped. A failed teardown step is reported in the summary and the rest still run.
- **A teardown step is skipped, not failed,** when a variable it uses was never defined. A missing or malformed hook file fails the bootstrap before anything starts, naming the config key and the file.
- **Paths** are relative to the test output folder, like `folders`, and the files live outside the folder `TestReader` scans (`TestCase/`), so they are not also run as tests. Make sure they are copied: list their folder in `ConfITTestFolders` (`TestCase;Hooks`) or add `<None Update>` entries.
- **Hooks run once per bootstrapped suite, which is once per fixture instance:** a test class using `IClassFixture<TestSuiteFixture>` bootstraps its own suite, so two such classes run the setup hook twice. Keep hook steps idempotent or generated (`{{$randomEmail}}`), and share one fixture across classes (an xUnit collection fixture) if setup must run once. A step that declares `vars` or `extract` must: variable names are process-wide, so a second fixture's setup fails with a collision naming the step.
- **Only a suite created by `SuiteBootstrapper` runs hooks.** A suite wired by hand gets a file's `teardown:` but no hooks. The hook steps run on the suite's own HTTP client with no filter, through the same pipeline as tests; the hook runner is disposed before the first test starts, so a component suite's mock server port is free.

📄 Live example: [`User.IntegrationTests/Hooks/`](../example/User.IntegrationTests/Hooks) and [`suite.config.yaml`](../example/User.IntegrationTests/suite.config.yaml)

#### `matcher` defaults

How response bodies are compared can be set once for the suite, in the `component:` section or an integration environment, and any test can override it with its own `matcher.mode` / `matcher.arrayOrder`:

```yaml
component:
  matcher:
    mode: subset        # strict (default) | subset
    arrayOrder: any     # ordered (default) | any
```

An unknown value fails when the config is loaded, naming the key and the allowed values. See [Relaxed matching](./matchers-and-patterns.md#relaxed-matching-mode-and-arrayorder). Turning `subset` on for a whole suite makes every test ignore extra response fields — do it only for a suite written that way.

📄 Live example: [`06-suite-default-matcher.yaml`](../example/User.ComponentTests.AppLauncher/TestCase/06-suite-default-matcher.yaml) with the `matcher:` block in the AppLauncher [`suite.config.yaml`](../example/User.ComponentTests.AppLauncher/suite.config.yaml)

#### `redactHeaders`

When a test fails, ConfIT prints the request it sent (see [The request that failed](./failure-output.md#the-request-that-failed)). Header values are masked in that output, and a failed header check never quotes them: `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie` and the header your `auth` block sets are always masked. List further header names under `redactHeaders`, in the `component:` section or in an integration environment block:

```yaml
component:
  redactHeaders:
    - X-Internal-Secret
```

Names ignore case. Bodies and URLs are printed as sent, so keep secrets in headers.

📄 Live example: [`User.IntegrationTests/suite.config.yaml`](../example/User.IntegrationTests/suite.config.yaml) (an integration suite sets it per environment, like `hooks`)

#### `${ENV_VAR}` interpolation

A string value in the section in use can reference an environment variable with `${VAR_NAME}`, except inside a list (`redactHeaders`) and in `integration.default`. The name is capitals, digits and underscores; `${my_var}` is left as written, without an error. Variables are resolved at load time. If a referenced variable is not set, `SuiteConfiguration` throws with a clear message identifying the field and file.

#### Copy to output

`suite.config.yaml` must be present in the test output directory at runtime. A project that references the ConfIT NuGet package gets it there automatically — see [Test files are copied automatically](#test-files-are-copied-automatically). Otherwise add this to your `.csproj`:

```xml
<None Update="suite.config.yaml">
  <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
```

---

## Bootstrapped Setup (Recommended)

`SuiteBootstrapper` reads `suite.config.yaml`, starts any required infrastructure, creates all ConfIT objects, and returns a `BootstrappedSuite`. Pass its `Context` property to `BaseTest`. Dispose the suite in the fixture's `Dispose()` — it prints the summary and shuts down infrastructure in the right order.

### Component fixture — in-process mode

```csharp
public class TestSuiteFixture : IDisposable
{
    private readonly BootstrappedSuite _suite;

    public TestSuiteFixture() =>
        _suite = SuiteBootstrapper.ForComponent<Startup>("suite.config.yaml",
            onStarted: services =>
            {
                // Optional: project-specific initialisation after the host is ready.
                // Use this for DB seeding, schema setup, or any setup that needs DI.
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<MyDbContext>();
                db.Database.EnsureCreated();
            });

    public TestSuiteContext Context => _suite.Context;

    public void Dispose() => _suite.Dispose();
}
```

`onStarted` fires after `WebApplicationFactory` boots the service and before any tests run. If your app seeds its own test data on startup (self-seeding pattern — see [AppLauncher](./app-launcher.md#self-seeding-pattern)), omit the callback entirely:

```csharp
_suite = SuiteBootstrapper.ForComponent<Startup>("suite.config.yaml");
```

📄 Live example: [`User.ComponentTests/SetUp/TestSuiteFixture.cs`](../example/User.ComponentTests/SetUp/TestSuiteFixture.cs)

---

### Integration fixture

```csharp
public class TestSuiteFixture : IDisposable
{
    private readonly BootstrappedSuite _suite;

    public TestSuiteFixture() =>
        _suite = SuiteBootstrapper.ForIntegration("suite.config.yaml");

    public TestSuiteContext Context => _suite.Context;

    public void Dispose() => _suite.Dispose();
}
```

Pass `environment: "qa"` to override the YAML `default` and env var lookup:

```csharp
_suite = SuiteBootstrapper.ForIntegration("suite.config.yaml", environment: "qa");
```

Select the environment at runtime:

```bash
TEST_ENVIRONMENT=qa TEST_TAGS=smoke dotnet test   # QA smoke run
dotnet test                                        # falls back to 'default' (local)
```

📄 Live example: [`User.IntegrationTests/TestSuiteFixture.cs`](../example/User.IntegrationTests/TestSuiteFixture.cs)

---

### Command mode (AppLauncher)

```csharp
public class TestSuiteFixture : IDisposable
{
    private readonly BootstrappedSuite _suite;

    public TestSuiteFixture() =>
        _suite = SuiteBootstrapper.ForCommand("suite.config.yaml");

    public TestSuiteContext Context => _suite.Context;

    public void Dispose() => _suite.Dispose();
}
```

`ForCommand` starts the external process from the `startup.command` in your YAML, waits for the readiness probe, and builds the HTTP client. Dispose shuts down the process and waits for port release. See [AppLauncher](./app-launcher.md) for full coverage: readiness probe options, stopCommand, the self-seeding pattern, language-agnostic testing, and the Makefile pre-build pattern.

📄 Live example: [`User.ComponentTests.AppLauncher/SetUp/TestSuiteFixture.cs`](../example/User.ComponentTests.AppLauncher/SetUp/TestSuiteFixture.cs)

---

### Custom matchers

Pass custom semantic matchers as the `customMatchers` parameter:

```csharp
_suite = SuiteBootstrapper.ForIntegration("suite.config.yaml",
    customMatchers: new Dictionary<string, SemanticMatcherFunc>
    {
        ["isDomainId"] = (token, _) =>
            token.Value<string>()?.StartsWith("DOM-") == true
                ? null
                : $"Expected domain ID starting with 'DOM-' but got: {token}"
    });
```

For full custom matcher documentation — signature, naming constraints, DSL usage — see [Extending ConfIT](./extending-confit.md#domain-specific-matchers--custommatchers).

---

### Auth profiles

Add an `auth:` block at the `component` or environment level. `SuiteBootstrapper` reads it, constructs the provider, and injects the header on every request — no C# required for bearer, OAuth2 client credentials, and API key auth. For full reference see [Auth Profiles](./auth-profiles.md).

---

### The test class

```csharp
public class UserTests : BaseTest, IClassFixture<TestSuiteFixture>
{
    public UserTests(TestSuiteFixture fixture, ITestOutputHelper output)
        : base(fixture.Context, new TestOutputLogger(output))
    {
    }

    [Theory]
    [MemberData(nameof(GetTestCasesForFolder), "TestCase")]
    public async Task ExecuteTest(string testName, JToken test, string sourceFile) =>
        await Execute(testName, test, sourceFile);

    public static IEnumerable<object[]> GetTestCasesForFolder(string folder) =>
        TestReader.GetTestsForAFolder(folder);
}
```

`TestReader.GetTestsForAFolder("TestCase")` discovers every `.json`, `.yaml` and `.yml` file directly in the `TestCase` output folder and yields `(testName, testBody, sourceFileName)` tuples. xUnit feeds each tuple as a theory row. Subfolders are copied but not read for tests: call `GetTestsForAFolder("TestCase/User")` for each one.

`BaseTest.Execute(testName, test, sourceFile)` accepts the raw `JToken` directly and resolves it to a `TestCase` internally using the folder paths from `_config` (`RequestBodyFolder`, `ResponseBodyFolder`). This works the same for every suite type. A test without `bodyFromFile` needs no folders. No explicit `ToTestCase` call is needed.

`TestOutputLogger` is a thin adapter; implement it in your test project:

```csharp
public class TestOutputLogger : ITestOutputLogger
{
    private readonly ITestOutputHelper _output;
    public TestOutputLogger(ITestOutputHelper output) => _output = output;
    public void Log(string msg) => _output.WriteLine(msg);
}
```

📄 Live example: [`User.ComponentTests/UserComponentTests.cs`](../example/User.ComponentTests/UserComponentTests.cs)

---

### Test files are copied automatically

`TestReader` reads from the build output folder, so every test file must be copied there. The ConfIT NuGet package does it for you: its MSBuild targets copy `suite.config.yaml` and every `.yaml`, `.yml`, `.json` and `.graphql` file under `TestCase/` (any depth, so `TestCase/Request/` and `TestCase/Response/` too) at the same relative paths. A project that references the package needs no `<None Update>` entry for them, and a new file is picked up on the next build.

Only those files are copied: `notes.md` under `TestCase/`, or `appsettings.Tests.json`, are not. List anything else yourself:

```xml
<ItemGroup>
  <None Update="appsettings.Tests.json">
    <CopyToOutputDirectory>Always</CopyToOutputDirectory>
  </None>
</ItemGroup>
```

Existing explicit `<None Update>` entries keep working, and their own `CopyToOutputDirectory` value wins. Two optional MSBuild properties in your `.csproj` change the behaviour:

| Property | Default | Effect |
|---|---|---|
| `ConfITCopyTestFiles` | `true` | `false` turns the automatic copy off: only files you list are copied |
| `ConfITTestFolders` | `TestCase` | Semicolon-separated folders, relative to the project, replacing the default (`Scenarios;TestCase` keeps both). `suite.config.yaml` is still copied |

```xml
<PropertyGroup>
  <ConfITTestFolders>Scenarios</ConfITTestFolders>
</PropertyGroup>
```

**Referencing ConfIT as a project, not a package** (for example from a clone of this repository): a `ProjectReference` does not receive the package's targets, so import them yourself, after your item groups:

```xml
<Import Project="..\..\src\ConfIT\build\ConfIT.targets" />
```

This relies on the SDK's default item globs, which declare the files as items; a project with `EnableDefaultItems` or `EnableDefaultNoneItems` set to `false` must list its files itself.

📄 Live example: [`User.IntegrationTests/User.IntegrationTests.csproj`](../example/User.IntegrationTests/User.IntegrationTests.csproj) imports the targets and lists no file; [`User.ComponentTests/User.ComponentTests.csproj`](../example/User.ComponentTests/User.ComponentTests.csproj) lists every file explicitly — both setups work.

---

## Adapter Chain (Custom Wiring)

Use the adapter chain when the bootstrapper doesn't expose what you need — for example, to use a custom `IAuthTokenProvider`.

```csharp
public class TestSuiteFixture : IDisposable
{
    public TestSuiteFixture()
    {
        var cfg = SuiteConfiguration.LoadComponent("suite.config.yaml");
        var initializer = new TestSuiteInitializer<Startup>(cfg.Startup.Settings!, authTokenProvider: cfg.ToAuthTokenProvider());

        // Project-specific: seed the database via DI
        using var scope = initializer.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MyDbContext>();
        db.Database.EnsureCreated();

        var suiteConfig = cfg.ToSuiteConfig();
        suiteConfig.ApiResponseFolder = Directory
            .CreateDirectory(Path.Combine(Environment.CurrentDirectory,
                cfg.Folders?.Response ?? "responses")).FullName;
        suiteConfig.CustomMatchers = new Dictionary<string, SemanticMatcherFunc>
        {
            ["isDomainId"] = (token, _) =>
                token.Value<string>()?.StartsWith("DOM-") == true ? null
                    : $"Expected domain ID starting with 'DOM-' but got: {token}"
        };

        Context = new TestSuiteContext(
            HttpClient:      initializer.TestHttpClient,
            Config:          suiteConfig,
            ProcessorFactory: new MyTestProcessorFactory(suiteConfig),
            Filter:          cfg.ToTestFilter(),
            ResultCollector: new TestResultCollector());

        _initializer = initializer;
    }

    public TestSuiteContext Context { get; }

    private readonly TestSuiteInitializer<Startup> _initializer;

    public void Dispose()
    {
        Context.ResultCollector?.Dispose();
        _initializer.Dispose();
    }
}
```

`SuiteConfiguration.LoadComponent` reads the `component` section, resolves `${ENV_VAR}` tokens, then checks the keys it knows. A key it does not know (`redactHeader`, `enableLog`) is ignored without an error, so check the spelling first when a setting has no effect. `SuiteConfiguration.LoadIntegration` reads the `integration` section and selects the active environment by checking, in order: the `environment` argument, the `TEST_ENVIRONMENT` env var, the `default` key in the file. An empty or blank value counts as not set, so the next one is used; a name the file does not have fails, listing the environments it does.

### `SuiteConfig` properties

| Property | Description |
|---|---|
| `ApiServerUrl` | Base URL from `api.url`, which the YAML must set. Informational: requests go to the address of the `TestHttpClient` in the context. |
| `MockServerUrl` | WireMock base URL. Omit or leave empty to disable mocking. |
| `EnableMockServerLogs` | Print WireMock request logs to the console. Set from YAML with `mock.enableLogs`. Useful when debugging a stub that will not match, or to discover what a service calls — see [Mock Interactions](./mock-interactions.md#discovering-what-a-service-calls). |
| `RequestBodyFolder` | Folder to resolve `bodyFromFile` paths in request definitions. |
| `ResponseBodyFolder` | Folder to resolve `bodyFromFile` paths in expected response definitions. |
| `ApiResponseFolder` | Folder where the actual response is written after each test that **passed**, as `<testname>.json`, `.txt` or `.xml` (name in lower case). An empty response (a `204`) writes no file. |
| `MatcherMode` / `MatcherArrayOrder` | Suite defaults for `matcher.mode` and `matcher.arrayOrder`, from `matcher:` in the YAML. A test's own setting wins. |
| `RedactHeaders` | Header names a failure report masks, beyond the always-masked set. Set from YAML with `redactHeaders` — see [`redactHeaders`](#redactheaders). |
| `CustomMatchers` | Additional named matchers — see [Extending ConfIT](./extending-confit.md#domain-specific-matchers--custommatchers). |

### `TestSuiteInitializer`

`TestSuiteInitializer<TProgram>` boots the service in-process using ASP.NET Core's `WebApplicationFactory`. Pass the app's `Startup` or `Program` class as the type argument; with minimal hosting, make the generated `Program` visible to the test project by adding `public partial class Program { }` to the app. The file named by `startup.settings` **replaces** the app's configuration sources (its own `appsettings.json`, environment variables and user secrets are not read), so it must hold every setting the app needs.

```csharp
var initializer = new TestSuiteInitializer<Startup>(
    "appsettings.Tests.json",
    services =>
    {
        // Optional: override services registered by the app.
        var descriptor = services.Single(
            s => s.ServiceType == typeof(DbContextOptions<MyDb>));
        services.Remove(descriptor);
        services.AddDbContext<MyDb>(o => o.UseInMemoryDatabase("test"));
    });
```

`initializer.TestHttpClient` routes requests through the in-process server — no network required. `initializer.Services` exposes the DI container for seeding.

---

## Manual Wiring

For cases where config doesn't come from a file at all, or where you need properties not reachable through either the bootstrapper or the adapter chain.

```csharp
public class TestSuiteFixture : IDisposable
{
    private readonly TestSuiteInitializer<Startup> _initializer;

    public TestSuiteFixture()
    {
        _initializer = new TestSuiteInitializer<Startup>("appsettings.Tests.json");

        var suiteConfig = new SuiteConfig
        {
            MockServerUrl     = "http://localhost:8888",
            ApiResponseFolder = Directory.CreateDirectory("responses").FullName
        };

        Context = new TestSuiteContext(
            HttpClient:      _initializer.TestHttpClient,
            Config:          suiteConfig,
            Filter:          TestFilter.CreateForTagsFromEnvVariable("TEST_TAGS"),
            ResultCollector: new TestResultCollector());
    }

    public TestSuiteContext Context { get; }

    public void Dispose()
    {
        Context.ResultCollector?.Dispose();
        _initializer.Dispose();
    }
}
```

The test class constructor is identical for all three paths:

```csharp
public UserTests(TestSuiteFixture fixture, ITestOutputHelper output)
    : base(fixture.Context, new TestOutputLogger(output))
{
}
```

---

## Shared Concepts

### Several test classes in one run

xUnit runs test classes in parallel, and ConfIT keeps some things for the whole process, so a suite split over several classes follows three rules:

- **Test names are unique across the run, not per class.** Results, `depends` and `{{Test.var}}` are keyed by name, and a value can be extracted under a name once. Two classes that run the same test file (one per environment, say) collide: give each its own folder, or run them in one class.
- **One mock server per test, one port.** ConfIT starts a WireMock server on `mock.url` when a test's class instance is created and stops it when the instance is disposed. Two classes that share a `mock.url` must not run in parallel: put them in one collection (below). A test whose port is taken fails at once with `mock.url … is in use`, naming this fix. A class that overrides `Dispose` must call `base.Dispose()`, or the port stays taken.
- **Share one fixture.** A hook runs once per fixture instance, and a collection runs its classes one after another. Put the classes in one xUnit collection with a collection fixture; each class takes the fixture in its constructor and drops `IClassFixture<>`, which would build a fixture (and run the hooks) per class again:

```csharp
[CollectionDefinition("Suite")]
public class SuiteCollection : ICollectionFixture<TestSuiteFixture> { }

[Collection("Suite")]
public class UserTests(TestSuiteFixture fixture, ITestOutputHelper output)
    : BaseTest(fixture.Context, new TestOutputLogger(output))
{
    public static IEnumerable<object[]> TestCases => TestReader.GetTestsForAFolder("TestCase/User");

    [Theory, MemberData(nameof(TestCases))]
    public Task ExecuteTest(string testName, JToken test, string sourceFile) => Execute(testName, test, sourceFile);
}

[Collection("Suite")]
public class OrderTests(TestSuiteFixture fixture, ITestOutputHelper output)
    : BaseTest(fixture.Context, new TestOutputLogger(output)) { /* the same, over TestCase/Order */ }
```

Classes in one collection run one after another, which also keeps the service's data from one class out of another's way.

### `TestFilter`

Controls which tests run. Passed inside `TestSuiteContext` — the bootstrapper builds it from the `filter:` section automatically. If no `filter:` section is present, the filter is `null` and all tests run.

When constructing manually:

```csharp
// Read tag list from TEST_TAGS — unset means all tests run
Filter = TestFilter.CreateForTagsFromEnvVariable("TEST_TAGS");

// Read test names from TEST_NAMES
Filter = TestFilter.CreateForTestsFromEnvVariable("TEST_NAMES");

// Hardcode tags or names (useful for local debugging)
Filter = TestFilter.CreateForTags("smoke");
Filter = TestFilter.CreateForTests("ShouldCreateAUser,ShouldGetUserById");
```

At runtime:

```bash
TEST_TAGS=smoke dotnet test
TEST_NAMES=ShouldCreateAUser,ShouldGetUserById dotnet test
```

### `TestResultCollector`

Accumulates pass/fail/skip results and prints a grouped summary table when the suite ends. The bootstrapper creates it automatically — dispose the `BootstrappedSuite` and the summary prints. When wiring manually, create it in the fixture and dispose it in `Dispose()`.

```
══════════════════════════════════════════════════════
  Suite Summary
══════════════════════════════════════════════════════

  errors.json
    ✓  ShouldReturnErrorIfUserNotExist               43ms
    ✗  ShouldNotCreateAUser_WhenValidationFails       89ms

  user.json
    ✓  ShouldCreateAUser                            118ms
    ✓  ShouldReturnUserForGivenEmailId               45ms

──────────────────────────────────────────────────────
  Total: 4   ✓ 3 passed   ✗ 1 failed   ⏭ 0 skipped
──────────────────────────────────────────────────────
```

### `TestOutputLogger`

`BaseTest` accepts an `ITestOutputLogger` to route log messages into xUnit's `ITestOutputHelper`. Implement a thin adapter in your test project:

```csharp
public class TestOutputLogger : ITestOutputLogger
{
    private readonly ITestOutputHelper _output;
    public TestOutputLogger(ITestOutputHelper output) => _output = output;
    public void Log(string msg) => _output.WriteLine(msg);
}
```

📄 Live example: [`User.ComponentTests/SetUp/TestOutputLogger.cs`](../example/User.ComponentTests/SetUp/TestOutputLogger.cs)
