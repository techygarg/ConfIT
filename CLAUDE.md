# CLAUDE.md

This file provides guidance to Claude Code when working with code in this repository.

## Project Overview

**ConfIT** is a .NET library for declarative API integration testing. Tests are defined in JSON or YAML files and executed against real or mocked HTTP services. The library handles request execution, mock setup, response matching, and test filtering — consumers only write test definitions and minimal C# glue code.

Two test modes:
- **Component tests** — service under test runs in-process (`TestSuiteInitializer`), external dependencies mocked via WireMock
- **Integration tests** — service runs out-of-process, all services real

---

## Repository Layout

```
src/ConfIT/              # Core library
  BaseTest.cs, TestFilter.cs, TestSuiteContext.cs, TestDependencyStore.cs,
  TestRunStatus.cs, SuiteBootstrapper.cs, BootstrappedSuite.cs   # root-level orchestration types
  Config/                # Suite configuration (YAML + manual), auth providers (AuthProvider/)
  Contract/              # Public interfaces (extension points)
  Extension/             # Extension methods
  Matching/              # Response validation (ResultMatcher, SemanticMatcher, MatchResult)
  Model/                 # Test definition data model (TestCase, TestApi, HttpPayload, Matcher, ...), plus the
                         # internal response-body annotation types (ResponseBodyInfo, ResponseBodyKind)
  Reader/                # Test file loading/parsing (TestReader, TestCaseResolver, YamlConverter)
  Reporting/             # Test result collection/output (TestResultCollector, ITestReporter)
  Runner/
    Http/                # HTTP client, in-process server initializer, response body reader
    Mock/                # WireMock.Net integration
    Boot/                # Out-of-process service launcher (AppLauncher, readiness probes)
  Variable/              # Cross-test variable store/inject/extract
  build/ConfIT.targets   # MSBuild targets packed to build/ + buildTransitive/: copy TestCase/** and suite.config.yaml to the output

test/PackCheck/Consumer/ # Clean consumer project built by `make pack.check` (outside both solutions)
test/ConfIT.UnitTest/    # Unit tests for the library itself
  Pipeline/              # Harness H: PipelineHarness runs a test definition (YAML/JSON text) through the real
                         # BaseTest pipeline against a stub HTTP handler — where negative paths are proven

example/
  User.Api/              # Sample ASP.NET Core service (net10.0)
  JustAnotherService/    # Sample dependency service (net10.0)
  User.ComponentTests/   # Component test suite, service in-process (net10.0)
  User.ComponentTests.AppLauncher/  # Component test suite, command mode: User.Api as a real process (net10.0)
  User.IntegrationTests/ # Integration test suite (net10.0)
```

---

## Build and Test Commands

**Always use `make` targets for building and testing — do not use `dotnet build` / `dotnet test` directly.**
The Makefile handles multi-target builds, service lifecycle, and DB resets correctly. Direct `dotnet` commands below are for reference only.

**Makefile — primary local workflow:**
```bash
make              # build + unit + component tests (default)
make test         # unit + component tests only
make unit         # unit tests only
make component    # component tests only (service in-process)
make component.applauncher  # component tests with User.Api started as a real process
make integration  # wipe DB, start services, run integration tests, run the `rerunnable` tests again, stop services
make skills       # validate the agent skills' scripts against every example suite
make pack.check   # pack the library, assert its package (no FluentAssertions; ships ConfIT.targets) and build a clean consumer against it
make docs.check   # check doc/, the README and the site entry points against the code (local, not in ci)
make examples.check # list capabilities with no example in the component, integration or AppLauncher suite (names found in src/; local, not in ci)
make website.check # build the website and check it: routes, search, repository links, images, page heads; ARGS=--live adds the deployed site (local, not in ci)
make capabilities # print every capability with the suites that show it (local)
make ci           # full pipeline: build + unit + component + component.applauncher + skills + pack + integration
make clean        # stop services, remove build artefacts and SQLite DB
make services-stop# kill running User.Api / JustAnotherService processes
make help         # list all targets with descriptions
```

**Core library (uses modern `.slnx` format):**
```bash
dotnet build './src/ConfIT.slnx' --configuration Release
dotnet test './test/ConfIT.UnitTest/ConfIT.UnitTest.csproj' --configuration Release
dotnet pack './src/ConfIT' --configuration Release
```

**Example projects:**
```bash
dotnet build './example/User.sln' --configuration Release

# Component tests (in-process, no external services needed)
cd example/User.ComponentTests && dotnet test

# Integration tests — use make integration; it handles service lifecycle and DB reset automatically
```

**Filter test runs at runtime:**
```bash
export TEST_NAMES="CreateUser,GetUserById"  # by name (strategy: tests)
export TEST_TAGS="lifecycle,user"           # by tag (strategy: tags)
```
The variable names are not library constants: each suite sets them with `filter.envVariable` in `suite.config.yaml`. The examples use `TEST_TAGS`.

---

## Target Frameworks

- **ConfIT library**: net10.0, net9.0
- **Unit tests**: net10.0, net9.0
- **Example projects**: net10.0

---

## Key Dependencies

| Package | Version | Purpose |
|---------|---------|---------|
| FluentAssertions | 7.2.0 | Assertions in unit tests only (Apache-2.0; the library itself references no assertion library) |
| JsonDiffPatch.Net | 2.5.0 | JSON structural diff in ResultMatcher |
| Newtonsoft.Json | 13.0.4 | JSON parsing throughout |
| WireMock.Net | 2.8.0 | HTTP mock server for component tests |
| Microsoft.AspNetCore.TestHost | framework-matched | In-process server for component tests |

---

## Architecture

### Core Components

**`BaseTest` (`src/ConfIT/BaseTest.cs`)**  
Abstract base class. Orchestrates test execution via template method pattern:
1. Skip checks: `depends:` prerequisites (`TestDependencyStore`), then the filter (`ShouldSkipTheTest`); a skipped test is recorded and stops here
2. Variable injection (`VariableInjector.Inject`), semantic-matcher spec validation and the pacing settings (`ExecutionPlan.From`: `api.retry`, `delayBeforeMs`/`delayAfterMs`, `request.timeoutMs`, an unsupported HTTP method — a bad value fails here, before any request, and is never retried)
3. Mock server setup (`HttpMockServer.Initialize`)
4. `ITestProcessor.Before(testApi)` — pre-request hook, then `delayBeforeMs`
5. The attempt loop (`BaseTest.SendUntilVerified`; one pass without `api.retry`): HTTP call (`TestHttpClient.Execute`, with the per-attempt `timeoutMs`), then the response body is read (`ResponseBodyReader`): empty or whitespace-only → JSON null, not JSON → its raw text flagged so it can never match `body`; reading never throws, so the status is checked before the body
6. `ITestProcessor.After(testApi, actualResponse)` — post-response hook (for the attempt that ends the loop; the last attempt keeps the order Log, After, Verify, a passing earlier one runs After after its verification)
7. Verification (`Verify`): `ResponseVerifier` checks the status code, the listed response headers and the body and returns every failure; any failure throws one `ConfITAssertionException` listing them all. In a retried test, an attempt that is not the last and throws anything (this, the send or the read) waits `intervalMs` and repeats; the last attempt's failure is the test's — a `ConfITAssertionException` led by `Failed after N attempts`, any other exception unchanged
8. After the attempt loop, mock verification (`SendVerifyAndCheckMocks`: `verify` counts and `mock.strict`), merged into the one failure list; then variable extraction (`VariableExtractor.Extract`), and the response body is saved (`SaveApiResponse`; nothing is written for an empty body), once; `delayAfterMs` runs in `RunTest`'s `finally`, after the result is recorded and the output printed

**`SuiteConfig` (`src/ConfIT/Config/SuiteConfig.cs`)**  
Configuration bag carried by `TestSuiteContext.Config` and passed to `BaseTest`:
- `MockServerUrl` — WireMock base URL (omit to disable mocking)
- `EnableMockServerLogs` — toggle WireMock request logs
- `ApiServerUrl` — base URL of service under test
- `ApiResponseFolder` — where actual responses are persisted (for dynamic linking)
- `RequestBodyFolder` — folder for external request body JSON files
- `ResponseBodyFolder` — folder for external expected response JSON files
- `CustomMatchers` — consumer-registered `matcher.semantic` functions (see DSL notes below)

**`TestSuiteContext` (`src/ConfIT/TestSuiteContext.cs`)**  
Record bundling everything `BaseTest` needs: `HttpClient`, `Config`, `ProcessorFactory`, `Filter`, `ResultCollector`. Passed to `BaseTest`'s primary constructor. A legacy 6-parameter constructor (`TestHttpClient, SuiteConfig, ITestProcessorFactory?, ITestOutputLogger?, TestFilter?, TestResultCollector?`) is kept on `BaseTest` for backward compatibility and forwards into the same context internally.

**`TestFilter` (`src/ConfIT/TestFilter.cs`)**  
Controls which tests run. Factory methods:
- `TestFilter.CreateForTests(string names)` / `CreateForTestsFromEnvVariable(string key)`
- `TestFilter.CreateForTags(string tags)` / `CreateForTagsFromEnvVariable(string key)`

**`TestHttpClient` (`src/ConfIT/Runner/Http/TestHttpClient.cs`)**  
Executes HTTP calls. Static factory: `TestHttpClient.Create(serverUrl, IAuthTokenProvider)`.  
Supports GET, POST, PUT, PATCH, DELETE. Injects auth header if provider returns a value.  
Sends `api.request.params` as a percent-encoded query string appended to `path` (a private URI builder in `Execute`): joined with `&` to any query already in `path`, and a key present in both is sent once with the `params` value.

**`ResponseBodyReader` (`src/ConfIT/Runner/Http/ResponseBodyReader.cs`, internal)**  
Turns a response into the `JToken` the pipeline passes to `After`, `Log`, `Verify`, `Extract` and `SaveApiResponse`, annotated with a `ResponseBodyInfo` (`src/ConfIT/Model/`): its `Kind` (`Empty`, `Json`, `NotJson`), `Content-Type` and raw text. An empty body is a null token marked `Empty`, which stays distinguishable from the JSON literal `null`; a non-JSON body is a string token marked `NotJson`; a `charset` .NET does not know is read as UTF-8 instead of throwing. Read the annotation with `ResponseBodyInfo.Of(token)` — a cloned token loses it. Every JSON text the library reads (responses, test files, fixtures, saved responses, the test-case round trips) goes through `Reader/JsonText.cs`, which leaves ISO-date-looking strings as strings; a new parse site must use it too, or a Date token on one side of a comparison will not equal the string on the other. `JsonText.ToInvariantString` is how a value becomes text (`matches`, `pattern`, `oneOf`, `{{variable}}` in a string).

**`TestSuiteInitializer<TStartup>` (`src/ConfIT/Runner/Http/TestSuiteInitializer.cs`)**  
Bootstraps an in-process `TestServer` from a `Startup` class. Use for component tests.  
Exposes `TestServer` and `TestHttpClient` after construction.

**`HttpMockServer` (`src/ConfIT/Runner/Mock/HttpMockServer.cs`)**  
Wraps WireMock.Net. Called by `BaseTest` to register mock interactions before each test.

**`ResultMatcher` (`src/ConfIT/Matching/ResultMatcher.cs`)**  
Static response validation. `MatchResponseBody(actual, expected, matcher, customMatchers)` returns a `MatchResult` record (`bool Passed`, `string? Description`) rather than asserting directly:
0. Decides the empty-body and non-JSON cases first via `BodyPresence.Check` (`Matching/BodyPresence.cs`): an omitted or null expected body expects an empty response; a body against an empty response fails with `response body was empty`, a body against an omitted one with `expected an empty body`, a non-JSON body with `response body is not JSON`. This runs before the matchers because it needs the `ResponseBodyInfo` annotation, which `DeepClone` drops
0b. Resolves `matcher.mode` / `arrayOrder` (`MatchSettings`) — the settings only change step 3's input, never the steps before it
1. Applies `semantic` matchers first via `SemanticMatcher.Evaluate` — every failing matcher is reported, an absent field is a failure (not an exception), and each evaluated field leaves the diff whether it held or not
2. Applies `pattern` — every field that does not match its regex is reported with its path, the pattern and the value, then removed from the diff; a pattern that addresses nothing is not a failure (a wildcard path over an empty array must pass)
3. Applies `ignore` — removes listed fields from both sides
4. Runs `JsonDiffPatch` (text diffs in `Simple` mode, so a long string shows as an expected and an actual value) on what is left; a non-null diff is one more failure via `DeltaFormatter`

All of this works on copies: neither the actual nor the expected body is changed. `MatchResult.Failures` lists each failure in that order and `Description` is them joined.

**`ResponseVerifier` (`src/ConfIT/Matching/ResponseVerifier.cs`, internal)**  
The single verification path: the status code first, then `ResultMatcher.MatchResponseBody`, none of them stopping the others, returning every failure as text. `BaseTest.Verify` (a `protected virtual` consumers may override) calls it and throws one `ConfITAssertionException` (root namespace, derives from `Exception` — the library references no test framework). One failure is the message on its own; several get an `N verification failures:` header and numbered entries. Later checks (headers, assertions, call verification) are added in `ResponseVerifier`.

**`TestReader` (`src/ConfIT/Reader/TestReader.cs`)**  
Reads test definitions from JSON or YAML (`.yaml`/`.yml`, via `YamlConverter`). Returns `IEnumerable<object[]>` of `(testName, JToken, sourceFileName)` for xUnit `[MemberData]`:
- `GetTestsForAFile(folder, filename)`
- `GetTestsForAFolder(folder)` — all `.json`/`.yaml`/`.yml` files in a folder, sorted alphabetically for deterministic ordering across platforms

---

## Extension Points (Interfaces)

All in `src/ConfIT/Contract/`:

| Interface | Purpose | Key Method |
|-----------|---------|-----------|
| `IAuthTokenProvider` | Inject auth into every request | `Token() → string` |
| `ITestOutputLogger` | Redirect test logs | `Log(string msg)` |
| `ITestProcessor` | Hook into test lifecycle | `Before(TestApi)`, `After(TestApi, JToken)` |
| `ITestProcessorFactory` | Resolve processor per test | `GetTestProcessor(string testName) → ITestProcessor` |

`ITestProcessor.Before` can mutate the `TestApi` (e.g., inject IDs from a previous test).  
`ITestProcessor.After` receives the actual response for data extraction / state storage.

---

## Test Definition DSL (JSON)

Full structure reference:

```json
{
  "TestName": {
    "tags": ["tag1", "tag2"],

    "mock": {
      "interactions": [
        {
          "request": {
            "method": "GET",
            "path": "/some/path",
            "params": { "queryParam": "value" },
            "headers": { "X-Header": "value" },
            "body": {},
            "bodyFromFile": "filename.json"
          },
          "response": {
            "statusCode": 200,
            "body": {},
            "bodyFromFile": "filename.json",
            "override": { "field": "merged-value" },
            "headers": { "Content-Type": "application/json" }
          }
        }
      ]
    },

    "api": {
      "request": {
        "method": "POST",
        "path": "/api/endpoint",
        "params": { "queryParam": "value" },
        "headers": { "X-Custom": "value" },
        "body": { "field": "value" },
        "bodyFromFile": "request-body.json",
        "override": { "field": "overrides-file-field" }
      },
      "response": {
        "statusCode": 201,
        "body": { "field": "expected-value" },
        "bodyFromFile": "expected-response.json",
        "override": { "field": "overrides-file-field" },
        "headers": {},
        "matcher": {
          "ignore": ["id", "createdAt", "nested__child__field"],
          "pattern": {
            "id": "^[0-9a-f-]{36}$",
            "nested__field": "\\d+"
          }
        }
      }
    }
  }
}
```

### DSL Field Notes

- **`bodyFromFile`** — loads JSON from `RequestBodyFolder` or `ResponseBodyFolder`; merged with `body` if both present
- **`override`** — deep-merges on top of whatever `bodyFromFile` loaded; allows per-test variation over shared fixture files
- **`params`** — on `api.request`, sent as the URL query string: keys and values are percent-encoded (write them plain) and appended to `path`, joined with `&` to a query already there; a key in both is sent once, with the `params` value. On a mock interaction `params` is *matched* against the service's outbound call instead
- **`body` (on `api.response`)** — omitted or `null` expects an *empty* body: a `204` passes with no `body` key, and a response that carries a body fails with `expected an empty body`. `body: {}` against an empty response fails with `response body was empty`; a body that is not JSON fails with `response body is not JSON`. The status code is always checked first; `extract` works on a bodyless response for `$.statusCode` and `$.headers[...]`
- **`matcher.ignore`** — fields removed from both sides before comparison; use `__` as path separator for nesting (e.g., `address__city`)
- **`matcher.pattern`** — field validated against regex, then excluded from structural diff; same `__` separator for nesting. It is removed from the response only (`semantic`, `ignore` and `assert` remove from both sides), so the expected body must leave it out
- **Non-JSON bodies** — the body kind follows `Content-Type` (`Runner/Http/ResponseBodyReader.cs`): JSON (`text/json` included), XML (converted by `XmlBodyConverter`: leaves are strings, repeated element = array, DOCTYPE rejected) or text (a string — but a `text/*` body that is a JSON object or array is JSON); with no recognised type, JSON if it parses else text. `ResponseBodyKind` is `Empty/Json/Text/Xml/NotJson` (`NotJson` = contradicts its JSON/XML label); the annotation always carries the raw text. `api.response.bodyText` is an exact raw-text match; `$.bodyText` is in the response document. An omitted `body` on text/XML is not compared exactly only when `bodyText`, `matcher.assert` or `matcher.semantic` states the text. `SaveApiResponse` writes `.txt`/`.xml`/`.json`
- **`matcher.assert`** — a list of `{ path, each?, <operator>: <operand>... }` entries evaluated over the response document `{ body, headers, statusCode }` (`Model/ResponseDocument.cs`, shared with `extract`); operators `exists, eq, ne, gt, gte, lt, lte, contains, in, matches, startsWith, endsWith, count` (the dictionary in `Matching/AssertionOperators.cs`, read by `tools/check-testcases.py`); operands are variable-injected and keep their type (`matcher.semantic`, `pattern` and `headers` values are injected too, keys are not); a path selecting several values needs `each: true`; `$.body` values an assertion judges leave the exact comparison on both sides (`ResultMatcher` claiming); unknown operators and bad operands fail before the request (`AssertionEvaluator.Validate`). Five more built-in semantic matchers share the operator code: `contains(x)`, `startsWith(x)`, `oneOf(a,b)`, `isUrl`, `isBoolean`
- **`matcher.mode` / `matcher.arrayOrder`** — `subset` ignores response fields the expectation does not mention (every depth; arrays keep their length), `any` matches arrays as multisets (duplicates counted); defaults `strict` / `ordered`, resolved test → suite (`<section>.matcher` in `suite.config.yaml`, applied by `BaseTest` to the resolved copy) → built-in. `Matching/MatchSettings.cs` holds the allowed values (read by `tools/check-testcases.py`) and `Matching/BodyAligner.cs` prunes and pairs on the cloned bodies before the diff: exact pairs by bipartite matching, near pairs by shared values, unpaired elements reported on their own; on a failing default comparison it also names moved elements. Invalid values fail at load (`TestReader`, `SuiteConfiguration`)
- **`api.response.headers`** — every listed header is compared with the response (names ignore case, content headers included, several values joined with `", "`, a null value asserts absence, `Content-Type` without parameters compares the media type); `matcher.headers.pattern` / `.semantic` validate header values by shape through the same regex and semantic registry as the body (`Matching/HeaderVerifier.cs`). Unlisted headers are never checked. Failures report after the status code and before the body
- **`teardown:` and suite hooks** — a file's top-level `teardown` (reserved; name -> step) is appended by `TestReader` as ordinary 3-column rows marked `$teardown` / `$teardownFor` (`TestCase.Teardown`/`TeardownFor`); `BaseTest.Execute` runs a marked step when one of its file's tests passed or failed (`TestDependencyStore.HasRun`), ignores filters, and records Skipped (never Failed) for an undefined variable or unmet `depends`. `<section>.hooks.setup`/`teardown` name DSL files (relative to the output folder, outside `TestCase/`): `SuiteBootstrapper` loads them before anything starts (`Reader/HookFile.cs`), runs setup after building the suite (`SuiteHooks`, a `SuiteHookRunner : BaseTest` on a thread-pool thread, disposed right after so a mock port is free), aborts startup (`BootstrappedSuite.AbortStartup`) if a step fails, and `BootstrappedSuite.Dispose` runs the teardown hook before the summary and the infrastructure disposal. Manual wiring gets file-level teardown only
- **Failure diagnostics** — a test that fails after its request was attempted prints the request (method, absolute URL, headers, body), the response (status, headers), the elapsed time and a `curl` line to the console channel, from `BaseTest.RunTest`'s catch block (`Reporting/FailureDiagnostics.cs`); the original exception is rethrown unchanged and passing/skipped tests print nothing extra. Header values are masked as they are recorded (`Runner/Http/HeaderRedactor.cs`): `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, the auth provider's header and `redactHeaders` from `suite.config.yaml` (`component:` / integration environment); bodies and URLs are printed as sent
- **`mock.strict`, `responses`, `verify`** — per interaction exactly one of `response` / `responses` (a list in call order, the last repeating; each entry hydrated and injected like `response`), optional `verify: { count | min and/or max, body, headers }` (a definition error unless one count is given; `body`/`headers` narrow which calls are counted, matched like a stub's request body), and `mock.strict: true` (any outbound request no stub matched fails the test, naming the closest stub; only for a test with a `mock:` block). `HttpMockServer.Initialize` validates and registers one mapping per interaction (a guid it defines; a `SequencedResponseProvider` with an atomic counter when `responses` is used — no WireMock scenarios), and the internal `VerifyAsync` reads the server's log entries after the attempt loop; `BaseTest.SendVerifyAndCheckMocks` merges those failures after the response failures into one `ConfITAssertionException` (a non-assertion exception from the loop propagates unchanged). Rules: `Runner/Mock/CallChecker.cs` (read by `tools/check-testcases.py`)
- **`delayMs`, `fault`, `bodyText`, `contentType` on a mock response** (a stub's `response` or any `responses` entry): `delayMs` waits before answering (`WithDelay`), `fault: emptyResponse | malformedChunk` drops the connection (`Runner/Mock/FaultResponseProvider`, which calls `HttpContext.Abort()`: WireMock.Net 2.8.0's own fault types answer a normal 200, so they are not used; no connection reset is offered), `bodyText` is a text/XML body sent as written, and the `Content-Type` is `contentType`, else the stub's own header, else `application/json`. `Runner/Mock/MockResponseRules` rejects impossible values and combinations when the mock is registered (`delayMs` < 0, an unsupported fault, `body` with `bodyText`, `fault` with a body, `contentType` with a Content-Type header) and `delayMs`/`fault`/`contentType` on `api.response` when the test starts, each naming the field. The fault names are the `["name"] =` dictionary in `Runner/Mock/MockFault.cs`, which `tools/check-testcases.py` reads
- **`api.retry` / `delayBeforeMs` / `delayAfterMs` / `request.timeoutMs`** — `api.retry: { attempts, intervalMs }` re-sends and re-verifies until the test's own verification passes (`attempts` counts every send, `1` = none); a failed verification, transport error or timeout is retried, a definition error never; `Before`, mocks, `vars`, `extract`, `SaveApiResponse` and the result row happen once, `After` and the comparison output once for the attempt that ended the loop. `timeoutMs` is per attempt (a `TimeoutException` naming it; above `HttpClient.Timeout` is a definition error); the delays are `api` keys (`delayBeforeMs` once before the first attempt, `delayAfterMs` once after the test, passed or failed, outside the reported duration). All plain whole numbers, validated by `Runner/ExecutionPlan.cs` (read by `tools/check-testcases.py`'s pacing rules)
- **`vars`** — a test-level map of named values, evaluated once per test in declaration order before anything else is injected and stored even when the test fails; reached as `{{name}}` inside the test (a test's own var wins over a same-named extracted one) and as `{{Test.name}}` from other tests, never by short name. The same name in both `vars` and `extract` is a `VariableCollisionException`; a name repeated inside `vars` is not detected (the file format keeps the last of a repeated key)
- **`{{$generator}}`** — `$uuid`, `$now` / `$now(+1d)`, `$timestamp`, `$randomInt(a,b)`, `$randomString(n)`, `$randomEmail`, `$runId`; usable wherever `{{variable}}` is, evaluated afresh per occurrence (`$runId` is stable per process; `CONFIT_RUN_ID` overrides it). A whole-value generator keeps its type (`$randomInt` and `$timestamp` are numbers, `$now` is a string — assert a response time with `isIsoDateTime`). `$`-names are recognised before any variable lookup; an unknown one, or a bad argument, throws `InvalidGeneratorException`. The names are the `["name"] =` dictionary in `Variable/ValueGenerators.cs`, which `tools/check-testcases.py` reads
- **`tags`** — matched against the env var named by `filter.envVariable` (`TEST_TAGS` in the examples); tests without matching tags are skipped

---

## xUnit Integration Pattern

```csharp
public class UserTests : BaseTest, IClassFixture<TestSuiteFixture>
{
    public UserTests(TestSuiteFixture fixture, ITestOutputHelper output)
        : base(fixture.Context, new TestOutputLogger(output))
    {
    }

    public static IEnumerable<object[]> TestCases =>
        TestReader.GetTestsForAFolder("TestCase");

    [Theory]
    [MemberData(nameof(TestCases))]
    public async Task ExecuteTest(string testName, JToken test, string sourceFile)
        => await Execute(testName, test, sourceFile);
}
```

`fixture.Context` is a `TestSuiteContext` (typically produced by `SuiteBootstrapper.ForComponent<TStartup>(...)` / `ForIntegration(...)`, exposed as `BootstrappedSuite.Context`). Request/response folders live on `SuiteConfig` inside that context — `Execute(testName, test, sourceFile)` resolves them internally, so call sites no longer need to call `test.ToTestCase(...)` manually. The legacy 6-parameter `BaseTest` constructor still works for fixtures that construct `TestHttpClient`/`SuiteConfig`/etc. individually rather than via a `TestSuiteContext`.

---

## Design Patterns in Codebase

| Pattern | Where |
|---------|-------|
| Template Method | `BaseTest.Execute` orchestrates the test workflow |
| Strategy | `ITestProcessor` — swap pre/post logic per test |
| Factory | `ITestProcessorFactory`, `TestHttpClient.Create`, `TestSuiteInitializer` |
| Fluent Builder | `BuilderExtension` wrapping WireMock DSL |
| Adapter | `TestOutputLogger` wraps xUnit's `ITestOutputHelper` |

---

## Active Development Direction

Recently shipped along this direction:
- **YAML test definition support** — `.yaml`/`.yml` files are read alongside JSON via `YamlConverter`
- **Semantic response matchers** — `matcher.semantic` resolves built-in named matchers (`isUuid`, `isIsoDate`, `isEmail`, ...) plus consumer-registered matchers via `SuiteConfig.CustomMatchers`, alongside `ignore` and `pattern`
- **Array-wildcard matcher segments** — a literal `*` segment in `ignore`/`pattern` paths (e.g. `errors__*__path`) matches across every element of an array regardless of length; see `Matching/ResultMatcher.cs`
- **Generated data and test variables** — `{{$uuid}}`/`{{$randomEmail}}`/... generators and a test-level `vars:` block (`Variable/ValueGenerators.cs`, `Variable/VariableInjector.cs`), so a suite can run twice against an environment that keeps its data; `make integration` runs the `rerunnable`-tagged tests a second time to prove it
- **GraphQL request support** — a `graphql` block (`query`/`queryFromFile`/`variables`/`operationName`) on `api.request` or a mock interaction's `request` compiles to the standard `{ query, variables, operationName }` body at hydration time (`Reader/TestCaseResolver.cs`), not execution time; see `doc/graphql-support.md`

Still ahead:
- Broader declarative capabilities to reduce the C# glue code consumers need to write

When adding matchers: `Matching/ResultMatcher.cs` (and `Matching/SemanticMatcher.cs` for named matchers) is the point of change for matching logic. When adding format support: `Reader/TestReader.cs` handles deserialization entry points.

---

## Development Conventions

- `example/` projects are reference implementations — validate any library changes against them before shipping
- All new code must compile and behave consistently across net9.0 and net10.0
- NuGet release is triggered by a git tag — no manual publish steps
- Use `#region` / `#endregion` for logical sections within a class — never comment banners (`// ── Section ───`)
- Test method naming: `Method_Condition_ExpectedOutcome` — e.g. `LoadComponent_MissingApiUrl_Throws`, `Apply_IsUuidWithValidUuid_Passes`
  - No noise prefixes: no `Should`, `When`, `With`, `Given`
  - Condition must be concrete: `_MissingApiUrl_`, `_EmptyString_`, `_PortAlreadyInUse_` — never vague like `_Invalid_`, `_BadValue_`, `_WhenThingsGoWrong_`
  - BDD flat naming (`Given_X_When_Y_Then_Z`) and nested class BDD were explicitly considered and rejected — this library tests parsing/validation/matching logic, not a business domain; BDD ceremony has no payoff here
- Test structure: Given / When / Then with blank line separation; `// Given`, `// When`, `// Then` inline comments on non-trivial tests
- Shared test helpers (builders, port allocation, file helpers) extracted to file-level static helpers — never duplicated across classes in the same file
- Prove negative paths (failure messages, error handling) with the pipeline harness in `test/ConfIT.UnitTest/Pipeline/`, not in the example suites — those must pass. `new PipelineHarness(new StubResponse(...))` runs a YAML/JSON test definition through the real `BaseTest.Execute` and `Run` returns an outcome holding the exception, so a test asserts on the message. It renames each run with a GUID (the variable and dependency stores are process-wide singletons), so give extracted variables names no other test uses

## Keeping the Docs in Sync

Documentation is kept in step with the code by the **`confit-docs` skill** (`.claude/skills/confit-docs/`, maintainer-only; it is not part of the shipped plugin). It is the single source of truth for what "documented" means, which page owns a concept, the page templates and the writing standards. Use it after finishing a feature ("document what we just built"), before a release ("audit the docs"), or whenever the docs may have drifted.

- It audits first and ends in a written gap report (`tmp/docs-audit/gap-report.md`); it changes pages only for gaps you approve.
- Its deterministic half is `python3 .claude/skills/tools/check-docs.py` (`make docs.check`; `--map` prints the feature map built from the example suites, `--format json` for tools). The example suites are the feature map, `src/ConfIT/` is the completeness check, `CHANGELOG.md` `[Unreleased]` drives `doc/upgrading.md`.
- The check is local only and is not part of `make ci` or the verification gate.
- The docs skill writes documentation only. A capability that has no example becomes a request for the `confit-examples` skill (`tmp/handoff/example-requests.md`); before it reports, it shows `git status` so you can see it touched nothing else.

## Keeping the Website in Sync

The website (`website/`, Docusaurus) renders `doc/` in place; what it adds is the sidebar, the homepage, the config, a link-rewriting plugin and the build. It is kept true by the **`confit-website` skill** (`.claude/skills/confit-website/`, maintainer-only). Use it after a feature, a docs change, a release, a Dependabot bump that touched `website/`, or whenever you want to know the site is right ("sync web").

- It audits first and ends in a written report (`tmp/website-audit/report.md`) of findings and opportunities; it changes `website/` only for what you approve.
- Its deterministic half is `python3 .claude/skills/tools/check-website.py` (`make website.check`: builds the site, then checks routes, search, links into the repository, images, numeric claims and page heads; `ARGS=--live` also compares with the deployed site and the last Deploy Docs run; `--inventory` lists every page with its sidebar category).
- A page's id in `website/sidebars.js` belongs to `confit-docs`; the rest of `website/` belongs to `confit-website`. Each hands the other a request under `tmp/handoff/` rather than editing across the line.
- The check is local only and is not part of `make ci` or the verification gate. Pull requests build the site on their own (`.github/workflows/website-build.yml`).

## Keeping Examples in Sync

Completeness of the examples is kept by the **`confit-examples` skill** (`.claude/skills/confit-examples/`, maintainer-only). `make examples.check` lists the capabilities no example demonstrates where the rules below say one belongs, and `make capabilities` shows every capability against the three suites. The truth it checks against is the names found in `src/`; a capability with no name in the code (a syntax such as `a__b`, a behaviour such as "teardown always runs") is judged by the skill reading the suites, not by the tool. The skill audits first and writes `tmp/examples-audit/coverage-report.md`, builds only what you approve, proves each example by making it fail, and may add a route to `example/User.Api` only with your approval for that route (it shows `git status` before it reports, so you can see nothing else changed). It is local only and not part of `make ci`.

The `example/` projects are not just demos — they run in CI as regression gates for the library at the component and integration level. When making any library change, the examples must stay current:

**When adding a new DSL feature** (new JSON/YAML fields, new matcher types, extraction, etc.):
- Add test cases in **both** `example/User.IntegrationTests/TestCase/` and `example/User.ComponentTests/TestCase/`. Component + integration coverage together is the primary confidence gate beyond unit tests — not optional.
- **New test definition files must be written in YAML (`.yaml`), not JSON.** JSON remains supported for existing files and backward compatibility; all new example test files use YAML.
- New YAML/JSON files in `User.ComponentTests/TestCase/` must be registered in `User.ComponentTests.csproj` under `<None Update>` with `<CopyToOutputDirectory>Always</CopyToOutputDirectory>` or they will not be discovered at runtime. (`User.IntegrationTests` is the exception: it imports `src/ConfIT/build/ConfIT.targets`, which copies `TestCase/**` and `suite.config.yaml`, so a new file there needs no entry — the component suites keep explicit entries as the manual pattern.)
- Component tests run JSON files alphabetically via `GetTestCasesForFolder`. Tests that depend on prior state (e.g., a created user) must live in the same file as their prerequisite — not a separate file.

**When changing existing behaviour** (response matching, request execution, filter logic):
- Review existing example test cases — update any that relied on the old behaviour
- Run `make component` to validate component-level behaviour

**When removing or deprecating an extension point** (interfaces, config fields):
- Check both example projects for usages and update or remove them before the library change ships

**Filters in fixtures**: Test filters in example fixtures (`TestFilter.CreateForTagsFromEnvVariable`) should not be hardcoded with `Environment.SetEnvironmentVariable` — that hides tests in CI. Let env vars be set externally; unset means all tests run.

**CI coverage**: The CI pipeline builds and tests both `User.ComponentTests` and `User.IntegrationTests` (integration requires running services). A library change that breaks example compilation or component tests must be fixed before merge.

---

## Maintainer Skills

Four maintainer-only skills live in `.claude/skills/` and are not shipped: `confit-docs` (keeps the documentation true to the code), `confit-examples` (keeps every capability demonstrated by a passing example), `confit-website` (keeps the website true, complete and good: `make website.check`, a report of findings and opportunities, and the homepage and sidebar copy) and `confit-feature` (carries a change from idea to done: the footprint of everything it must touch is written first and checked against the diff at the end). [.claude/skills/README.md](.claude/skills/README.md) is their reference: what each does, how to use it, why it exists, the shared tools (`make docs.check`, `make examples.check` and `make website.check`, all in `.claude/skills/tools/`) and how to add a skill. `make docs.check` fails if a skill has no section there.

## Maintainer Agents

Three subagents in `.claude/agents/` take the repeated parts of review-and-fix work out of the main session: `finding-fixer` (one finding: failing test, smallest fix, `make unit`, a short report), `change-auditor` (read-only review of a change set from one angle) and `release-notes-keeper` (keeps `CHANGELOG.md` and `doc/upgrading.md` true to the code). The main session orchestrates and owns every decision; the shared memory of a review is `tmp/review-ledger.md` (git-ignored). [.claude/agents/README.md](.claude/agents/README.md) says what each is for and how they fit together.

## Agent Skills

Three agent skills live in `skills/` at the repository root and are documented in
[doc/ai-skills.md](doc/ai-skills.md):

- **`confit-suite-setup`** — wiring a suite: startup mode, `suite.config.yaml`, fixture, test class, auth, filters
- **`confit-component-tests`** — developer, mid-implementation: works from the controller plus the mocks behind it
- **`confit-integration-tests`** — QA, post-deployment: black box, works from a spec/collection, assumes no source

Authoring is split by **persona**, not by feature. The two produce nearly the same artifact but are
different jobs — different input, state model, matcher instinct and achievable test matrix. Do not
merge them back.

The skills are **not** shipped in the NuGet package — they are distributed as agent plugins
only. The repository root doubles as a plugin root (`.claude-plugin/`, `.codex-plugin/`; further
agents get one manifest directory each). Installing a plugin clones the whole repository, which is
what lets the skills read `example/` and `doc/` directly.

`skills/` must stay at the repository root: the manifests name `./skills/`, and
`skills/confit-suite-setup/scripts/reference-path.sh` resolves the reference by finding a
directory holding `example/`, `doc/` and `skills/` as siblings. Work on the skills locally with
`claude --plugin-dir .` rather than copying them anywhere.

**`confit-suite-setup` must not gain template files again.** It was rebuilt to read the live
`example/` suites precisely because embedded copies of the fixture, config and `.csproj` went
stale — `example/` took 21 commits in twelve months. New setup patterns go into `example/`, where
CI runs them, and `example/README.md` records what is structural versus demo-specific.

`tools/` holds only what users and CI run: `tools/check-testcases.py` (test definitions) and
`tools/verify-suite.sh` (project wiring: references, config, fixture, and whether every test and
fixture file reaches the output directory), which the shipped skills call, and `tools/pack-check.sh`
(packs a unique prerelease, asserts the package lists no FluentAssertions and ships ConfIT.targets,
builds the clean consumer in three variants and purges the version; run by `make pack.check`,
`PACK_CHECK_SDK` pins a second SDK). The two skill scripts must report zero errors against every
suite in `example/` — `make skills` enforces this and runs as part of `make ci`. Each reads ground
truth from `src/ConfIT/` (supported frameworks, built-in matcher names) rather than hardcoding it,
so they do not drift. The maintainer skills' checkers live with those skills, in `.claude/skills/tools/`.

---

## Curated References

- [.NET API docs](https://learn.microsoft.com/en-us/dotnet/api/) — official Microsoft reference
- [WireMock.Net docs](https://github.com/WireMock-Net/WireMock.Net/wiki) — mock server configuration
- [Newtonsoft.Json docs](https://www.newtonsoft.com/json/help/html/Introduction.htm) — JSON serialization
- [FluentAssertions docs](https://fluentassertions.com/introduction) — assertion patterns
- [xUnit docs](https://xunit.net/docs/getting-started/v3/cmdline) — test framework integration
- [NuGet packaging docs](https://learn.microsoft.com/en-us/nuget/create-packages/creating-a-package-dotnet-cli) — library publishing
