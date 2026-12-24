# Extending ConfIT

ConfIT is intentionally declarative-first. The JSON DSL handles the majority of real-world test scenarios — requests, mocks, matching, variable flow — without any C# code. The extension points in this document exist for the minority of cases that genuinely need code: custom auth schemes, request signing, side effects, domain-specific assertions, conditional logic that can't be expressed in JSON.

Reach for the DSL first. Reach for these when the DSL can't express it.

---

## Auth — declarative and custom

See **[Auth Profiles](./auth-profiles.md)** for the complete auth reference: bearer, OAuth2 client credentials, API key, custom header keys, OAuth2 WireMock testing pattern, YAML-based header verification, `IAuthTokenProvider` interface, custom C# implementations, and when to use each approach.

---

## Routing ConfIT logs to xUnit output — `ITestOutputLogger`

ConfIT prints each test's block (bodies, matchers, a failed request) to the console. An `ITestOutputLogger` receives the skip notices, and whatever your subclass passes to `Log(string)`. Without one, a skipped test is visible only in the suite summary. To route them to xUnit's `ITestOutputHelper` — so they appear in your IDE's test output pane — implement the adapter and pass it to `BaseTest`.

**Interface:**

```csharp
public interface ITestOutputLogger
{
    void Log(string msg);
}
```

**Minimal adapter — the complete implementation:**

```csharp
public class TestOutputLogger : ITestOutputLogger
{
    private readonly ITestOutputHelper _output;

    public TestOutputLogger(ITestOutputHelper output) =>
        _output = output;

    public void Log(string msg) =>
        _output.WriteLine(msg);
}
```

Pass it in your test class constructor:

```csharp
public UserTests(TestSuiteFixture fixture, ITestOutputHelper output)
    : base(fixture.Context, new TestOutputLogger(output))
{ }
```

Full wiring context is shown in [suite-setup.md](suite-setup.md).

📄 Live example: [`User.ComponentTests/SetUp/TestOutputLogger.cs`](../example/User.ComponentTests/SetUp/TestOutputLogger.cs)

---

## Imperative hooks around each test — `ITestProcessor` and `ITestProcessorFactory`

> **Before reaching for this:** `ITestProcessor` is a legacy escape hatch. The majority of cases it was historically used for — passing a created resource's ID into a later request, injecting dynamic values into paths or bodies — are now fully covered by the `extract` + `{{inject}}` DSL. Try those first. If you can express it declaratively, do so. `ITestProcessor` may be removed or deprecated in a future version.
>
> Only use `ITestProcessor` when you have exhausted the declarative options and genuinely need C# — request signing, writing to an external system, conditional mutations based on runtime state, or side effects that have no DSL equivalent. See [variable-extraction-and-injection.md](variable-extraction-and-injection.md) to confirm `extract` and `{{inject}}` cannot cover your case before proceeding.

`ITestProcessor` lets you run code immediately before a request is sent and immediately after a response is received.

### Interfaces

```csharp
public interface ITestProcessor
{
    void Before(TestApi testApi);
    void After(TestApi testApi, JToken actualResponse);
}

public interface ITestProcessorFactory
{
    ITestProcessor? GetTestProcessor(string testName);
}
```

### `Before(TestApi testApi)`

Called after variable injection but before the HTTP request is sent. Mutations to `testApi` — path, body, headers — take effect on the outgoing request. By the time `Before` fires, any `{{variables}}` in the test definition have already been substituted; your mutations layer on top.

**Example — computing a request signature:**

```csharp
public class SignedRequestProcessor : ITestProcessor
{
    public void Before(TestApi testApi)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var signature = ComputeSignature(testApi.Request.Body, timestamp);
        testApi.Request.Headers ??= new Dictionary<string, string>();
        testApi.Request.Headers["X-Timestamp"] = timestamp;
        testApi.Request.Headers["X-Signature"] = signature;
    }

    public void After(TestApi testApi, JToken actualResponse) { }
}
```

### `After(TestApi testApi, JToken actualResponse)`

Called after the HTTP response is received, before assertions run. `actualResponse` is the parsed JSON body — JSON null when the response is empty (a `204`), and the raw text as a string when the body is text (or contradicts its JSON/XML content type); an XML body is its converted JSON object ([Non-JSON responses](./test-file-format.md#non-json-responses)). Use `After` for side effects: writing response data to a shared store, triggering an audit log, or capturing state for diagnostics. It fires regardless of whether the test will pass or fail — do not treat it as a success callback.

In a test with [`api.retry`](./test-file-format.md#retry-delays-and-timeouts), `Before` is called once, before the first attempt, and `After` once, with the response of the attempt that ended the loop. A retried test that passes before its last attempt runs `After` after the verification that passed it, so a change `After` makes to the body can't affect that verification; on the last attempt, and in every test without `retry`, `After` still runs first.

The pacing settings (`api.retry`, `delayBeforeMs`, `delayAfterMs`, `request.timeoutMs`) are read and validated before `Before` runs, so changing them inside `Before` has no effect, and a method it changes is not checked until the request is sent.

### Factory pattern

`ITestProcessorFactory.GetTestProcessor(string testName)` is called once per test. Return the appropriate processor for that test name, or `null` if the test needs no processor.

**Example factory:**

```csharp
public class TestProcessorFactory : ITestProcessorFactory
{
    private readonly SuiteConfig _config;

    public TestProcessorFactory(SuiteConfig config) => _config = config;

    public ITestProcessor? GetTestProcessor(string testName) => testName switch
    {
        "ShouldCreateASignedOrder" => new SignedRequestProcessor(),
        "ShouldAuditUserCreation"  => new AuditWriterProcessor(_config),
        _                          => null
    };
}
```

Pass the factory through the fixture and into `BaseTest`. When using the bootstrapper, inject the factory via the `with` expression on the context record:

```csharp
// Fixture — add factory to the bootstrapped context
public TestSuiteFixture()
{
    var suite = SuiteBootstrapper.ForComponent<Startup>("suite.config.yaml");
    Context = suite.Context with
    {
        ProcessorFactory = new TestProcessorFactory(suite.Context.Config)
    };
    _suite = suite;
}

public TestSuiteContext Context { get; }

// Test class constructor — unchanged
: base(fixture.Context, new TestOutputLogger(output))
```

When using the adapter chain directly, populate `TestSuiteContext` with the factory:

```csharp
Context = new TestSuiteContext(
    HttpClient:      initializer.TestHttpClient,
    Config:          suiteConfig,
    ProcessorFactory: new TestProcessorFactory(suiteConfig),
    Filter:          cfg.ToTestFilter(),
    ResultCollector: new TestResultCollector());
```

If no test in a suite needs a processor, pass `null` — this is the common case and both example suites do exactly that.

---

## Overriding `BaseTest`

Your test class derives from `BaseTest`, so it can change how a test runs by overriding the members the base class marks `protected virtual`. Reach for these only when the declarative options (matchers, `assert`, `extract`, `retry`, hooks) can't say what you need.

| Member | Called | Default behaviour | Override to |
|---|---|---|---|
| `Execute(string testName, JToken test, string? sourceFile)` | once per test, from your `[Theory]` | loads the test's body files, then calls the `TestCase` overload | wrap every test: time it, log around it, run extra setup |
| `Execute(string testName, TestCase testCase, string? sourceFile)` | once per test, after its files are loaded | skips the test (cleanup of a file that did not run, an unmet `depends:`, the filter), otherwise runs the pipeline | add a skip rule, or inspect the resolved `TestCase` |
| `Verify(HttpResponseMessage response, JToken actual, JToken expected, TestApi testApi)` — `expected` is null when the test omits `body` | once per attempt: once for a normal test, up to `attempts` times with `api.retry` | checks the status, the listed headers, the assertions and the body, and throws one `ConfITAssertionException` listing every failure | add a check ConfIT can't express, or replace the verdict |
| `SaveApiResponse(string folder, string testName, JToken response)` | once, after a test passed | writes `<testname>.json`, `.txt` or `.xml` under the configured response folder; nothing for an empty body or when no folder is set | redirect or redact the saved responses |
| `Dispose()` | after every test, when xUnit disposes the test class instance; release shared resources in the fixture instead | disposes the mock server | release your own resources (call `base.Dispose()`) |

```csharp
public class UserTests : BaseTest, IClassFixture<TestSuiteFixture>
{
    // ...constructor and [Theory] as usual...

    protected override void Verify(HttpResponseMessage response, JToken actual, JToken expected, TestApi testApi)
    {
        base.Verify(response, actual, expected, testApi);          // the checks the test declares

        if (response.Headers.Contains("X-Debug"))                  // a rule of your own
            throw new ConfITAssertionException(new[] { "X-Debug must not be sent outside development" });
    }
}
```

**What an override must keep doing**

- **Call `base.Verify`, or throw `ConfITAssertionException`.** An exception from `Verify` means "this attempt failed": the test fails, or, with `api.retry`, is tried again. An override that returns without checking turns every test green.
- **Mock checks are not in `Verify`.** `verify:` and `mock.strict` are judged once, after the last attempt, outside `Verify`, so an override can't switch them off.
- **Keep it fast and repeatable.** With `retry`, `Verify` runs once per attempt; it should not change state.

**The failure type.** ConfIT references no assertion or test framework. A failed verification is a `ConfITAssertionException` (an `Exception`), which every test framework reports as a failure. Its `Failures` list holds each failure and its message joins them: one failure is the message on its own, several read `N verification failures:` followed by a numbered list, and a test that used up its retries starts with `Failed after N attempts. The last attempt:` (see [Reading failure output](./failure-output.md#when-the-attempts-run-out)). Earlier versions brought FluentAssertions into your project transitively; if your own tests use it, add the reference yourself ([Upgrading](./upgrading.md)).

No example suite overrides these members, because the example test classes stay minimal on purpose. The behaviour above is pinned by `VerifyOverrideTests`.

📄 Pinned by: [`ConfIT.UnitTest/Pipeline/VerifyOverrideTests.cs`](../test/ConfIT.UnitTest/Pipeline/VerifyOverrideTests.cs)

---

## Domain-specific matchers — `CustomMatchers`

When the same domain-specific assertion recurs across many tests, register it as a named matcher. Once registered, it is available by name in the `semantic` block of any test in that suite, exactly like built-in matchers.

**`SemanticMatcherFunc` signature:**

```csharp
// Return null on success; return a failure message string on failure
public delegate string? SemanticMatcherFunc(JToken value, string? parameter);
```

The second argument is the parameter parsed from `name(param)` syntax in the DSL — it is `null` for plain `name` usage.

**Example — validating a proprietary domain ID format (`DOM-{n}`):**

When using the bootstrapper, pass the dictionary as `customMatchers`:

```csharp
_suite = SuiteBootstrapper.ForComponent<Startup>("suite.config.yaml",
    customMatchers: new Dictionary<string, SemanticMatcherFunc>
    {
        ["isDomainId"] = (token, _) =>
            token.Value<string>()?.StartsWith("DOM-") == true
                ? null
                : $"Expected domain ID starting with 'DOM-' but got: {token}"
    });
```

When wiring manually, set `SuiteConfig.CustomMatchers` directly:

```csharp
suiteConfig.CustomMatchers = new Dictionary<string, SemanticMatcherFunc>
{
    ["isDomainId"] = (token, _) =>
        token.Value<string>()?.StartsWith("DOM-") == true
            ? null
            : $"Expected domain ID starting with 'DOM-' but got: {token}"
};
```

**Usage in the DSL:**

```json
"response": {
  "statusCode": 201,
  "body": {},
  "matcher": {
    "semantic": {
      "domainRef": "isDomainId"
    }
  }
}
```

**Constraints:**

- Custom matcher names must not conflict with built-in names. An attempt throws `ArgumentException` before any HTTP call.
- Custom matchers are scoped to the suite where they are registered — they are not shared across suites.
- The `parameter` argument is `null` when the DSL uses plain `"isDomainId"` syntax. It receives the parsed string when the DSL uses `"isDomainId(someParam)"`.

For the full matcher catalogue and the built-in names that are reserved, see [matchers-and-patterns.md](matchers-and-patterns.md).
