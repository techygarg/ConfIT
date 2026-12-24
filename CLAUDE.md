# CLAUDE.md

This file provides guidance to Claude Code when working with code in this repository.

## Project Overview

**ConfIT** is a .NET library for declarative API integration testing. Tests are defined in JSON or YAML files and executed against real or mocked HTTP services. The library handles request execution, mock setup, response matching, and test filtering — consumers only write test definitions and minimal C# glue code.

Two test modes:
- **Component tests** — service under test runs in-process (`TestSuiteInitializer`) or as a process the AppLauncher starts (command mode), external dependencies mocked via WireMock
- **Integration tests** — service runs out-of-process, all services real

---

## Build and Test Commands

**Always use `make` targets for building and testing — do not use `dotnet build` / `dotnet test` directly.**
The Makefile handles multi-target builds, service lifecycle and DB resets; `make help` lists every target. `make build` builds the library with its warnings as errors (NuGet advisories excepted); `make tools.check` runs the tests of `tools/` and `skills` starts with it; `make ci` is the full pipeline (build, unit, component, component.applauncher, tools.check, skills, pack, integration); `docs.check`, `examples.check`, `website.check` and `capabilities` are local only and not part of it.

Test runs are filtered by the environment variable a suite names in `filter.envVariable` (`suite.config.yaml`); the names are not library constants. The examples use `TEST_TAGS`.

---

## Key Dependencies

FluentAssertions stays on 7.x (Apache-2.0) and is used by the unit tests only: the library itself references no assertion library, and `make pack.check` fails if the package lists FluentAssertions. `Scriban.Signed` and `Microsoft.AspNetCore.WebUtilities` are direct references only to lift the vulnerable versions WireMock.Net brings in (`ConfIT.csproj` says when to remove them); `YamlDotNet` is 18.x for the same reason.

---

## Architecture

### Core Components

**`BaseTest` (`src/ConfIT/BaseTest.cs`)**  
Abstract base class a consumer inherits and overrides: both `Execute` overloads, `Verify`, `SaveApiResponse`, `Log(string)` and `Dispose` are virtual, `ShouldSkipTheTest` and `Log(JToken, ...)` are protected helpers the library itself no longer calls, and the protected fields are here. Most of it hands the work to `TestPipeline`; the exceptions are `SaveApiResponse` (to `ApiResponseFile`), `Log(JToken, ...)` (to `TestConsole`) and `Log(string)`, which writes itself. An override must keep being reached: the token `Execute(string, JToken, string?)` calls the virtual `Execute(string, TestCase, string?)`, and the pipeline calls `Verify` and `SaveApiResponse` through the instance (two delegates, no more; a third means the split is wrong). The public and protected surface is pinned by `test/ConfIT.UnitTest/PublicApi.approved.txt`.

`BaseTest`'s legacy 6-parameter constructor is kept for backward compatibility with existing fixtures; it forwards into a `TestSuiteContext`. Do not remove it.

**`TestPipeline` (`src/ConfIT/TestPipeline.cs`, internal)**  
What happens to one test, in order (`SuiteHookRunner` runs a hook file's steps through it with no consumer class in between):
1. Skip checks (`Run`): the file's teardown (`$teardown`), `depends:` prerequisites (`TestDependencyStore`), then the filter (`Excludes`; `BaseTest.ShouldSkipTheTest` is only a consumer's way to ask it); a skipped test is recorded, its line goes to the output logger directly (not through the virtual `Log`), and it stops here
2. Variable injection (`VariableInjector.Inject`), the suite's matcher defaults, validation of what the expected response alone can show (`ValidateDefinition`: matcher settings, semantic specs, `assert` entries, patterns, mock-only fields, `extract` paths) and the pacing settings (`ExecutionPlan.From`: `api.retry`, `delayBeforeMs`/`delayAfterMs`, `request.timeoutMs`, an unsupported HTTP method — a bad value fails here, before any request, and is never retried)
3. Mock server setup (`HttpMockServer.Initialize`); the server is built after the header redactor, so a failure there leaves no port bound
4. `ITestProcessor.Before(testApi)` — pre-request hook, then `delayBeforeMs`
5. The attempt loop (`AttemptRunner.SendUntilVerified`; one pass without `api.retry`): HTTP call (`TestHttpClient.Execute`, with the per-attempt `timeoutMs`), then the response body is read (`ResponseBodyReader`): empty or whitespace-only → JSON null; JSON → parsed, XML → converted, text → a string that can match a string `body`; a body that contradicts its JSON/XML label → its raw text flagged `NotJson`, which can match no `body`; reading never throws, so the status is checked before the body
6. `ITestProcessor.After(testApi, actualResponse)` — post-response hook (for the attempt that ends the loop; the last attempt keeps the order comparison output (`TestConsole.Comparison`), After, Verify, a passing earlier one runs After after its verification)
7. Verification (`Verify`): `ResponseVerifier` checks the status code, the listed response headers and the body and returns every failure; any failure throws one `ConfITAssertionException` listing them all. In a retried test, an attempt that is not the last and throws anything (this, the send or the read) waits `intervalMs` and repeats; the last attempt's failure is the test's — a `ConfITAssertionException` led by `Failed after N attempts`, any other exception unchanged. A definition error that only a response can show (`DefinitionError`: an `assert` path that selects several values without `each`) ends the test at once, whatever attempts are left
8. After the attempt loop, mock verification (`AttemptRunner.Run` asks `HttpMockServer.VerifyAsync`, which uses `MockCallVerifier`: `verify` counts and `mock.strict`), merged into the one failure list; then variable extraction (`VariableExtractor.Extract`), and the response body is saved (`SaveApiResponse`, by default `Reader/ApiResponseFile`; nothing is written for an empty body), once; `delayAfterMs` runs in `TestPipeline.RunTest`'s `finally`, after the result is recorded and the output printed

**`ResponseBodyReader` (`src/ConfIT/Runner/Http/ResponseBodyReader.cs`, internal)**  
Turns a response into the `JToken` the pipeline passes to `After`, the comparison output, `Verify`, `Extract` and `SaveApiResponse`, annotated with a `ResponseBodyInfo` (`src/ConfIT/Model/`): its `Kind` (`Empty`, `Json`, `Text`, `Xml`, `NotJson`), `Content-Type` and raw text. An empty body is a null token marked `Empty`, which stays distinguishable from the JSON literal `null`; a text body is a string token marked `Text`, XML is converted and marked `Xml`, and a body that contradicts its JSON/XML label is a string token marked `NotJson`; a `charset` .NET does not know is read as UTF-8 instead of throwing. Read the annotation with `ResponseBodyInfo.Of(token)` — a cloned token loses it. Every JSON text the library reads (responses, test files, fixtures, saved responses, the test-case round trips) goes through `Model/JsonText.cs`, which leaves ISO-date-looking strings as strings; a new parse site must use it too, or a Date token on one side of a comparison will not equal the string on the other. `JsonText.ToInvariantString` is how a value becomes text (`matches`, `pattern`, `oneOf`, `{{variable}}` in a string).

**`ResultMatcher` (`src/ConfIT/Matching/ResultMatcher.cs`)**  
Static response validation. `MatchResponseBody(actual, expected, matcher, customMatchers)` returns a `MatchResult` record (`bool Passed`, `string? Description`) rather than asserting directly:
0. Decides the empty-body and non-JSON cases first via `BodyPresence.Check` (`Matching/BodyPresence.cs`): an omitted or null expected body expects an empty response; a body against an empty response fails with `response body was empty`, a body against an omitted one with `expected an empty body`, a non-JSON body with `response body is not JSON`. This runs before the matchers because it needs the `ResponseBodyInfo` annotation, which `DeepClone` drops
0b. Resolves `matcher.mode` / `arrayOrder` (`MatchSettings`) — the settings only change the diff's input (`BodyAligner` runs after `ignore`), never the steps before it
1. Applies `semantic` matchers first via `SemanticMatcher.Evaluate` — every failing matcher is reported, an absent field is a failure (not an exception), and each evaluated field leaves the diff whether it held or not
2. Applies `pattern` — every field that does not match its regex is reported with its path, the pattern and the value, then removed from the diff; a pattern that addresses nothing is not a failure (a wildcard path over an empty array must pass)
3. Applies `ignore` — removes listed fields from both sides; the `$.body` values `matcher.assert` judges leave both sides too (`JudgedValues`)
4. Runs `JsonDiffPatch` (text diffs in `Simple` mode, so a long string shows as an expected and an actual value) on what is left; a non-null diff is one more failure via `DeltaFormatter`; when the default comparison differs, `MovedElements` first names the elements that only moved

All of this works on copies: neither the actual nor the expected body is changed. `MatchResult.Failures` lists each failure in that order and `Description` is them joined.

**`ResponseVerifier` (`src/ConfIT/Matching/ResponseVerifier.cs`, internal)**  
The single verification path for the response. In report order: the status code, the listed headers (`HeaderVerifier`), `matcher.assert` (`AssertionEvaluator`), `bodyText`, then the body (`ResultMatcher.MatchResponseBody`); none stops the others, and every failure is returned as text. `TestPipeline.Verify` (which `BaseTest.Verify`, a `protected virtual` consumers may override, calls) uses it and throws one `ConfITAssertionException` (root namespace, derives from `Exception` — the library references no test framework). One failure is the message on its own; several get an `N verification failures:` header and numbered entries. Mock call verification (`verify`, `mock.strict`) is not here: `AttemptRunner.Run` runs it after the attempt loop and merges its failures into the same exception.

---

## Test Definition DSL

The full structure is in `doc/test-file-format.md` and `src/ConfIT/Model/`. The notes below record the behaviour and code location behind each key.

### DSL Field Notes

- **`bodyFromFile`** — loads JSON from `RequestBodyFolder` or `ResponseBodyFolder`; it replaces an inline `body` if both are present (`TestCaseResolver.HydratePayload`)
- **`override`** — deep-merges into the content `bodyFromFile` loaded (an array's objects each get it; a list inside is appended to); allows per-test variation over shared fixture files. Without `bodyFromFile` it does nothing
- **`params`** — on `api.request`, sent as the URL query string: keys and values are percent-encoded (write them plain) and appended to `path`, joined with `&` to a query already there; a key in both is sent once, with the `params` value. On a mock interaction `params` is *matched* against the service's outbound call instead
- **`body` (on `api.response`)** — omitted or `null` expects an *empty* body: a `204` passes with no `body` key, and a response that carries a body fails with `expected an empty body`. `body: {}` against an empty response fails with `response body was empty`; a body that is not JSON fails with `response body is not JSON`. The status code is always checked first; `extract` works on a bodyless response for `$.statusCode` and `$.headers[...]`
- **`matcher.ignore`** — fields removed from both sides before comparison; use `__` as path separator for nesting (e.g., `address__city`)
- **`matcher.pattern`** — field validated against regex, then excluded from structural diff; same `__` separator for nesting. It is removed from the response only (`semantic`, `ignore` and `assert` remove from both sides), so the expected body must leave it out
- **Non-JSON bodies** — the body kind follows `Content-Type` (`Runner/Http/ResponseBodyReader.cs`): JSON (`text/json` included), XML (converted by `XmlBodyConverter`: leaves are strings, repeated element = array, DOCTYPE rejected) or text (a string — but a `text/*` body that is a JSON object or array is JSON); with no recognised type, JSON if it parses else text. `ResponseBodyKind` is `Empty/Json/Text/Xml/NotJson` (`NotJson` = contradicts its JSON/XML label); the annotation always carries the raw text. `api.response.bodyText` is an exact raw-text match; `$.bodyText` is in the response document. An omitted `body` on text/XML is not compared exactly only when `bodyText`, `matcher.assert` or `matcher.semantic` states the text. `ApiResponseFile` (`SaveApiResponse`) writes `.txt`/`.xml`/`.json`
- **`matcher.assert`** — a list of `{ path, each?, <operator>: <operand>... }` entries evaluated over the response document `{ body, headers, statusCode }` (`Model/ResponseDocument.cs`, shared with `extract`); operators `exists, eq, ne, gt, gte, lt, lte, contains, in, matches, startsWith, endsWith, count` (the dictionary in `Matching/AssertionOperators.cs`, read by `tools/check-testcases.py`); operands are variable-injected and keep their type (`matcher.semantic`, `pattern` and `headers` values are injected too, keys are not); a path selecting several values needs `each: true`; `$.body` values an assertion judges leave the exact comparison on both sides (`Matching/JudgedValues.cs`); unknown operators and bad operands fail before the request (`AssertionEvaluator.Validate`). Five more built-in semantic matchers share the operator code: `contains(x)`, `startsWith(x)`, `oneOf(a,b)`, `isUrl`, `isBoolean`
- **`matcher.mode` / `matcher.arrayOrder`** — `subset` ignores response fields the expectation does not mention (every depth; arrays keep their length), `any` matches arrays as multisets (duplicates counted); defaults `strict` / `ordered`, resolved test → suite (`<section>.matcher` in `suite.config.yaml`, applied by `TestPipeline` to the resolved copy) → built-in. `Matching/MatchSettings.cs` holds the allowed values (read by `tools/check-testcases.py`) and `Matching/BodyAligner.cs` prunes and pairs on the cloned bodies before the diff: exact pairs by bipartite matching, near pairs by shared values, unpaired elements reported on their own; on a failing default comparison it also names moved elements. Invalid values fail at load (`TestReader`, `SuiteConfiguration`)
- **`api.response.headers`** — every listed header is compared with the response (names ignore case, content headers included, several values joined with `", "`, a null value asserts absence, `Content-Type` without parameters compares the media type); `matcher.headers.pattern` / `.semantic` validate header values by shape through the same regex and semantic registry as the body (`Matching/HeaderVerifier.cs`). Unlisted headers are never checked. Failures report after the status code and before the body
- **`teardown:` and suite hooks** — a file's top-level `teardown` (reserved; name -> step) is appended by `TestReader` as ordinary 3-column rows marked `$teardown` / `$teardownFor` (`TestCase.Teardown`/`TeardownFor`); `TestPipeline.Run` runs a marked step when one of its file's tests passed or failed (`TestDependencyStore.HasRun`), ignores filters, and records Skipped (never Failed) for an undefined variable or a `depends` prerequisite that failed or was skipped. `<section>.hooks.setup`/`teardown` name DSL files (relative to the output folder, outside `TestCase/`): `SuiteBootstrapper` loads them before anything starts (`Reader/HookFile.cs`), runs setup after building the suite (`SuiteHooks`, a `SuiteHookRunner` holding a `TestPipeline`, on a thread-pool thread, disposed right after so a mock port is free), aborts startup (`BootstrappedSuite.AbortStartup`) if a step fails, and `BootstrappedSuite.Dispose` runs the teardown hook before the summary and the infrastructure disposal. Manual wiring gets file-level teardown only
- **Failure diagnostics** — a test that fails after its request was attempted prints the request (method, absolute URL, headers, body), the response (status, headers), the elapsed time and a `curl` line to the console channel, from `TestPipeline.RunTest`'s catch block (`Reporting/FailureDiagnostics.cs`); the original exception is rethrown unchanged and passing/skipped tests print nothing extra. Header values are masked as they are recorded (`Runner/Http/HeaderRedactor.cs`): `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, the auth provider's header and `redactHeaders` from `suite.config.yaml` (`component:` / integration environment); bodies and URLs are printed as sent
- **`mock.strict`, `responses`, `verify`** — per interaction exactly one of `response` / `responses` (a list in call order, the last repeating; each entry hydrated and injected like `response`), optional `verify: { count | min and/or max, body, headers }` (a definition error unless one count is given; `body`/`headers` narrow which calls are counted, matched like a stub's request body: an exact comparison, text as written and case-sensitive, from `Runner/Mock/BuilderExtension.JsonBodyMatcher`, where both WireMock flags, `ignoreCase` and `regex`, are off — switching off only `regex` leaves values ignoring case), and `mock.strict: true` (any outbound request no stub matched fails the test, naming the closest stub; only for a test with a `mock:` block). `HttpMockServer.Initialize` validates and registers one mapping per interaction (a guid it defines; a `SequencedResponseProvider` with an atomic counter when `responses` is used — no WireMock scenarios), and the internal `VerifyAsync` reads the server's log entries after the attempt loop; `AttemptRunner.Run` merges those failures after the response failures into one `ConfITAssertionException` (a non-assertion exception from the loop propagates unchanged). Rules: `Runner/Mock/CallChecker.cs` (`tools/check-testcases.py` repeats them)
- **`delayMs`, `fault`, `bodyText`, `contentType` on a mock response** (a stub's `response` or any `responses` entry): `delayMs` waits before answering (`WithDelay`), `fault: emptyResponse | malformedChunk` drops the connection (`Runner/Mock/FaultResponseProvider`, which calls `HttpContext.Abort()`: WireMock.Net 2.8.0's own fault types answer a normal 200, so they are not used; no connection reset is offered), `bodyText` is a text/XML body sent as written, and the `Content-Type` is `contentType`, else the stub's own header, else `application/json`. `Runner/Mock/MockResponseRules` rejects impossible values and combinations when the mock is registered (`delayMs` < 0, an unsupported fault, `body` with `bodyText`, `fault` with a body, `contentType` with a Content-Type header) and `delayMs`/`fault`/`contentType` on `api.response` when the test starts, each naming the field. The fault names are the `["name"] =` dictionary in `Runner/Mock/MockFault.cs`, which `tools/check-testcases.py` reads
- **`api.retry` / `delayBeforeMs` / `delayAfterMs` / `request.timeoutMs`** — `api.retry: { attempts, intervalMs }` re-sends and re-verifies until the test's own verification passes (`attempts` counts every send, `1` = none); a failed verification, transport error or timeout is retried, a definition error never; `Before`, mocks, `vars`, `extract`, `SaveApiResponse` and the result row happen once, `After` and the comparison output once for the attempt that ended the loop. `timeoutMs` is per attempt (a `TimeoutException` naming it; above `HttpClient.Timeout` is a definition error); the delays are `api` keys (`delayBeforeMs` once before the first attempt, `delayAfterMs` once after the test, passed or failed, outside the reported duration). All plain whole numbers, validated by `Runner/ExecutionPlan.cs` (`tools/check-testcases.py`'s pacing rules repeat them)
- **`vars`** — a test-level map of named values, evaluated once per test in declaration order before anything else is injected and stored even when the test fails; reached as `{{name}}` inside the test (a test's own var wins over a same-named extracted one) and as `{{Test.name}}` from other tests, never by short name. The same name in both `vars` and `extract` is a `VariableCollisionException`; a name repeated inside `vars` is not detected (the file format keeps the last of a repeated key)
- **`{{$generator}}`** — `$uuid`, `$now` / `$now(+1d)`, `$timestamp`, `$randomInt(a,b)`, `$randomString(n)`, `$randomEmail`, `$runId`; usable wherever `{{variable}}` is, evaluated afresh per occurrence (`$runId` is stable per process; `CONFIT_RUN_ID` overrides it). A whole-value generator keeps its type (`$randomInt` and `$timestamp` are numbers, `$now` is a string — assert a response time with `isIsoDateTime`). `$`-names are recognised before any variable lookup; an unknown one, or a bad argument, throws `InvalidGeneratorException`. The names are the `["name"] =` dictionary in `Variable/ValueGenerators.cs`, which `tools/check-testcases.py` reads
- **`tags`** — matched against the env var named by `filter.envVariable` (`TEST_TAGS` in the examples); tests without matching tags are skipped

---

## Where to Change Things

- Matching logic: `Matching/ResultMatcher.cs`, and `Matching/SemanticMatcher.cs` for named matchers; a value already judged leaves the comparison through `Matching/JudgedValues.cs`. File reading and format support: `Reader/TestReader.cs`.
- The order of what happens to a test: `TestPipeline.cs` (before and after the request) and `AttemptRunner.cs` (the attempts); what a consumer may override stays in `BaseTest.cs`.
- Mock behaviour: `Runner/Mock/`. Console output: `Reporting/`.
- `tools/check-testcases.py` reads the library's source for what it checks, and a source that is there but yields no names is an error, never silence. The names: `Matching/SemanticMatcher.cs`, `Matching/AssertionOperators.cs`, `Matching/MatchSettings.cs`, `Variable/ValueGenerators.cs` and `Runner/Mock/MockFault.cs` (the `["name"] =` entries — keep an entry in that form there, and nowhere else in the file), and the HTTP methods, the cases of the `"GET" =>` switch in `Runner/RequestMethod.cs`. The keys: the `public ... { get; set; }` properties of the classes in `Model/` and `Config/` (a property whose type is another class is a nested mapping; a Dictionary or `JToken` is free-form), spelled as the file spells them, so a new property is known to it with no change to the tool. It folds case only where ConfIT does: keys bound to a property, the method, `mode` / `arrayOrder` and fault names; `api`, `api.request`, `api.response`, `depends`, the section names, the operators, matcher names and generators are read with case. A key no class has is a warning with the nearest name; only what ConfIT itself rejects is an error. `tools/test_check_testcases.py` (`make tools.check`) tests it.

### Folder rules and what is internal

Which folder of `src/ConfIT` may use which other is one table in `test/ConfIT.UnitTest/BoundaryTests.cs`, checked from the source text — `using` lines, aliases, `global using`, full `ConfIT.` names and partly qualified ones such as `Config.Validate.X` (`GlobalUsings.cs` may import no ConfIT namespace); a child folder sees its parent's types without a `using`, so the parent stands in its row when used (it also lists which folders may name the root types `TestRunStatus` and `TestFilter`). A new folder or a new import needs a row there, in the open.

Almost everything is internal. The public surface is what a consumer names or overrides: `BaseTest`, `TestSuiteContext`, `SuiteBootstrapper` and `BootstrappedSuite`; the config types (with `AuthConfig`, the only auth type; the providers are internal) and the model types; the runtime (`TestHttpClient`, `HttpMockServer`, `TestSuiteInitializer`, `AppLauncher` and its config types); the run's bookkeeping (`TestFilter`, `TestRunStatus`, `TestResultCollector`, `TestDependencyStore`, `VariableStore` with its four exceptions, `TestReader`); matching (`MatchResult`, `ResultMatcher`, `SemanticMatcherFunc`); `ConfITAssertionException`, three extension classes and the contracts (`ITestProcessor`, `ITestProcessorFactory`, `ITestOutputLogger`, `IAuthTokenProvider`). `PublicApi.approved.txt` is the full list. The helpers (`TestPipeline`, `AttemptRunner`, `SemanticMatcher`, `DeltaFormatter`, `TestCaseResolver`, `VariableInjector`, `VariableExtractor`, `TestColor`, the verifiers and `Reporting/` internals) are not. `PublicApiTests` fails on any difference from `PublicApi.approved.txt`; edit that file only for a change you mean, and say it in the CHANGELOG and `doc/upgrading.md`.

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
- Unit tests live in the folder of the source they test (`Matching/` for `src/ConfIT/Matching/`); shared helpers (`TestPort`, `PublicApiDescriber`) are in `Support/`
- Test structure: Given / When / Then with blank line separation; `// Given`, `// When`, `// Then` inline comments on non-trivial tests
- Shared test helpers (builders, port allocation, file helpers) extracted to file-level static helpers — never duplicated across classes in the same file
- Prove negative paths (failure messages, error handling) with the pipeline harness in `test/ConfIT.UnitTest/Pipeline/`, not in the example suites — those must pass. `new PipelineHarness(new StubResponse(...))` runs a YAML/JSON test definition through the real `BaseTest.Execute` and `Run` returns an outcome holding the exception, so a test asserts on the message. It renames each run with a GUID (the variable and dependency stores are process-wide singletons), so give extracted variables names no other test uses

## Maintainer Skills and Agents

The maintainer-only skills in `.claude/skills/` (`confit-feature`, `confit-docs`, `confit-examples`, `confit-website`) and subagents in `.claude/agents/` are not shipped; their references are [.claude/skills/README.md](.claude/skills/README.md) and [.claude/agents/README.md](.claude/agents/README.md). `make docs.check` fails if a skill has no section in the skills README. Their checks (`docs.check`, `examples.check`, `website.check`) are local only, not part of `make ci`.

## Keeping Examples in Sync

`make examples.check` lists capabilities with no example where the rules below say one belongs; the `confit-examples` skill builds and proves the missing ones.

The `example/` projects are not just demos — they run in CI as regression gates for the library at the component and integration level. When making any library change, the examples must stay current:

**When adding a new DSL feature** (new JSON/YAML fields, new matcher types, extraction, etc.):
- A response, matcher, variable or lifecycle capability: add test cases in **both** `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/` — not optional.
- A mock capability (stubs, `verify`, `strict`, faults, `responses`): the component **and** the AppLauncher suite (`example/User.ComponentTests.AppLauncher/`). The integration suite has no mocks by design.
- A command-mode startup key (`command`, `env`, `readiness`, ...): the AppLauncher suite. Any other `suite.config.yaml` key: at least one suite.
- **New test definition files must be written in YAML (`.yaml`), not JSON.** JSON remains supported for existing files and backward compatibility; all new example test files use YAML.
- New YAML/JSON files in `User.ComponentTests/TestCase/` must be registered in `User.ComponentTests.csproj` under `<None Update>` with `<CopyToOutputDirectory>Always</CopyToOutputDirectory>` or they will not be discovered at runtime. (`User.IntegrationTests` is the exception: it imports `src/ConfIT/build/ConfIT.targets`, which copies `TestCase/**` and `suite.config.yaml`, so a new file there needs no entry — the component suites keep explicit entries as the manual pattern.)
- Each suite reads its test files (YAML and JSON) in alphabetical order (`TestReader.GetTestsForAFolder`). Tests that depend on prior state (e.g., a created user) must live in the same file as their prerequisite — not a separate file.

**When changing existing behaviour** (response matching, request execution, filter logic):
- Review existing example test cases — update any that relied on the old behaviour
- Run `make component` to validate component-level behaviour

**When removing or deprecating an extension point** (interfaces, config fields):
- Check every example project for usages and update or remove them before the library change ships

**Filters in fixtures**: Test filters in example fixtures (`TestFilter.CreateForTagsFromEnvVariable`) should not be hardcoded with `Environment.SetEnvironmentVariable` — that hides tests in CI. Let env vars be set externally; unset means all tests run.

**CI coverage**: `make ci` runs all three example suites — component, AppLauncher and integration (integration requires running services). A library change that breaks example compilation or component tests must be fixed before merge.

## Agent Skills

The agent skills in `skills/` (documented in [doc/ai-skills.md](doc/ai-skills.md)) ship as agent plugins, never in the NuGet package; the repository root doubles as the plugin root (`.claude-plugin/`, `.codex-plugin/`). Work on them with `claude --plugin-dir .`.

- **Do not merge `confit-component-tests` and `confit-integration-tests`.** Authoring is split by persona (developer from the controller and its mocks; QA black-box from a spec), not by feature: different input, state model, matcher instinct and test matrix.
- **`skills/` must stay at the repository root**: the manifests name `./skills/`, and `skills/confit-suite-setup/scripts/reference-path.sh` finds the reference as a directory holding `example/`, `doc/` and `skills/` as siblings.
- **`confit-suite-setup` must not gain template files again.** It reads the live `example/` suites because embedded copies went stale; new setup patterns go into `example/` (`example/README.md` says what is structural versus demo-specific).
- **`tools/` holds only what users and CI run** (`check-testcases.py`, `verify-suite.sh`, `pack-check.sh`). The two skill scripts must report zero errors against every suite in `example/` (`make skills`, part of `make ci`) and read ground truth from `src/ConfIT/` rather than hardcoding it. The maintainer skills' checkers live in `.claude/skills/tools/`.
