# Architecture Compass — ConfIT

## Session Status

| Phase                  | Status       | Agreed     |
|------------------------|--------------|------------|
| Scan + Interview       | complete     | —          |
| Current Architecture   | in-progress  | —          |
| Recommended Direction  | in-progress  | —          |
| Gap Assessment         | in-progress  | —          |
| First Moves (Buckets)  | in-progress  | —          |

> 2026-12-22: revisited after the staleness check (last agreement 2026-06-06; ~55 → ~110 source files).
> 2026-12-24: the refactor of `src/ConfIT` and its unit tests is on the branch `refactor/clean-boundaries` (see Current Architecture and the Progress Log). Current Architecture describes the code on that branch. The June Recommended Direction, Gap Assessment and Buckets are kept as history; what is still open is under "Open structural items". All phases wait for the maintainer's confirmation.

---

## Repository Identity

- **Language:** C# / .NET (multi-target: net9.0, net10.0)
- **Type:** NuGet library — consumers extend `BaseTest` and write JSON/YAML test definitions
- **Size:** 124 source files / ~7.1k lines (2026-12-24; ~55 files in June), single project `src/ConfIT/`; the last release is 3.2.0, and 4.0.0 is unreleased
- **Test surface:** `test/ConfIT.UnitTest/` (library unit tests) + `example/User.ComponentTests/` + `example/User.IntegrationTests/` (regression gates)
- **Delivery:** NuGet release triggered by git tag; no manual publish
- **Scope:** Core library only (`src/ConfIT/`). Example projects are regression gates, not the subject of restructuring — they must stay compilable after every bucket.

---

## Why We're Doing This

No fires. This is proactive quality work on a well-written open-source library that has grown organically. Features (YAML config, variable system, semantic matchers, auth profiles, process launcher) landed in convenient places rather than the right places. The result is accretion marks: a `Server/` folder that contains no server code, a `Util/` folder that holds three unrelated concerns, a DTO hierarchy that does file I/O on itself, and a static config field that is a race condition in waiting.

No previous attempt. Starting fresh from a clean scan.

**2026-12-22 revisit:** the June buckets were largely carried out. Since then about 20 features have landed (ASSERT-001…010, FLOW-001…006, MOCK-001/002, FIX-001…003, ENV-003…005, GraphQL), many of them in the last few weeks. The maintainer has not yet reviewed them for structure and boundaries. They asked for a deep look at where boundaries are polluted, where abstractions are missing and which classes belong in other folders.

**Risks:** hidden path contracts. `tools/check-testcases.py` (part of `make ci` via `make skills`) reads 5 source files by hard path and by a `["name"] =` pattern: `Matching/SemanticMatcher.cs`, `Matching/AssertionOperators.cs`, `Matching/MatchSettings.cs`, `Variable/ValueGenerators.cs` and `Runner/Mock/MockFault.cs`. A dictionary it cannot find or parse switches that check off without an error, so compare `make capabilities` before and after touching one. The rules of `ExecutionPlan`, `MockResponseRules` and `CallChecker` are written a second time in the checker, not read. The maintainer checkers (`.claude/skills/tools/`) scan `Model/`, `Config/`, `Contract/` and `BaseTest.cs`. `CLAUDE.md` names many file paths and members. The public surface is pinned by `test/ConfIT.UnitTest/PublicApi.approved.txt` and the folder rules by `BoundaryTests.cs`, so both fail a build instead of waiting for a review.

---

## Team Vision & Guardrails

**Config direction:** YAML is the future entry point. `SuiteConfiguration.LoadComponent()` / `LoadIntegration()` is where consumers will start. `SuiteConfig` (the manual property bag) is an internal adapter artifact heading toward internal visibility.

**Next capability areas:** Richer reporting (graphical output), better suite summaries, OpenAPI integration. The reporting seam needs explicit room to grow — it cannot stay co-located with unrelated utilities.

**Fixture ceremony:** Zero. Mandatory infrastructure (`VariableStore`, `TestDependencyStore`) stays as singletons. Consumers must not be asked to wire them up. This is a design value, not a gap. The singletons stay.

**Architectural style:** No formal pattern imposed. This is a pragmatic utility library. The goal is: right things in the right places, with clear seams for the next capabilities.

**Naming:** `Contract/` stays (already familiar in this repo; `Abstractions/` not adopted).

---

## Archaeology Findings

- **No dead code found.** Every module has active callers.
- **No duplicate functionality** — variable inject/extract/store are cleanly separated.
- **`VariableInjector.Inject()` clones via JSON round-trip** (`SerializeObject` + `DeserializeObject`) — implicit deep clone. Should become a named `TestCaseResolver.Resolve()` step (see Bucket 2).
- **`SemanticMatcher.ValidateSpecs()`** called per-test in `BaseTest.RunTest` — could be moved to load-time in `TestReader`. Low priority; note for later.
- **`BuilderExtension`** is `public static` but extends WireMock internals (`IRequestBuilder`, `IResponseBuilder`). Consumers will never call these directly. Should be `internal`. *(resolved)*

**2026-12-22 re-scan, with the state on 2026-12-24:**
- **Dead code:** `Reporting/ITestReporter` was planted in June, never wired in, and no longer matched what the collector records. *(deleted)*
- **Public but unused by the library:** `ListExtensions` and `DictionaryExtensions`. *(deleted; six more helper types are internal now, see the CHANGELOG)* `JTokenExtensions.ToTestCase` has no caller in the library either and stays public. *(open: a candidate for a later major version)*
- **Dead imports:** all three example test classes write `using ConfIT.Extension;` and use nothing from it. *(open: examples were out of scope)*
- **Duplicated vocabulary:** the auth types and the filter strategies were each spelled out in `SuiteConfiguration` and again in `SuiteConfigurationExtensions`. *(one home each: `AuthProviders`, `FilterConfig`)* The list of HTTP methods was borrowed from `TestHttpClient` or copied. *(`Runner/RequestMethod`)*
- **Duplicated clone:** `TestCaseResolver` and `VariableInjector` each cloned a `TestCase` with their own JSON round trip. *(`JsonText.Copy`)*
- **Duplicated removal:** the rule "a value already judged leaves the comparison" was written once for matchers and once for assertions. *(`JudgedValues`)*
- **Not a duplicate:** `matcher.mode` / `arrayOrder` are checked at load and again at test start. The second check covers definitions built in code and suite defaults, so it stays.
- **Stale test layout:** `test/ConfIT.UnitTest/Server/` and `Util/` still mirrored the source layout from before June. *(the tests now follow the folders of the source they test)*
- **Injection coverage is complete.** GraphQL is folded into `body` before injection. Every new DSL field still has to be threaded by hand through `TestCaseResolver`, `VariableInjector`, a validator and `tools/check-testcases.py`.


---

## Domain Map

One bounded context — the test execution pipeline:

```
Test Definition (JSON/YAML on disk)
  → Reader          (parse, validate dependency order)
  → Resolver        (hydrate: load BodyFromFile, apply Override)
  → Injector        (substitute variables from VariableStore)
  → Executor        (HTTP call via TestHttpClient; mock setup via HttpMockServer)
  → Matcher         (status code + body diff + semantic assertions)
  → Extractor       (pull values from response into VariableStore)
  → Recorder        (status into TestDependencyStore; result into TestResultCollector)
```

This pipeline is the core concept. The transformation goal is to make each stage a legible, independently testable unit.

---

## Current Architecture

*Scanned 2026-12-22, updated 2026-12-24 to the branch `refactor/clean-boundaries`. In-progress until the maintainer confirms it.*

**Verdict: drift, now repaired.** June's intent still holds: a small, pragmatic library with no setup ceremony, a legible pipeline and the right things in the right places. The second wave of features had decayed the seams between folders and piled into `BaseTest`, `HttpMockServer`, `SemanticMatcher` and `BodyAligner`. Each of those now does one thing. What is left needs a breaking release or a decision by the maintainer.

### Resolved since June

- `Server/` became `Runner/`; `Util/` was dissolved into `Matching/`, `Reader/` and `Reporting/`; `DTO.cs` was split into one file per type.
- `TestCaseResolver` exists and the model types no longer do file I/O. `TestSuiteContext` exists, and `BaseTest`'s config is an instance field.
- `TestHttpClient` builds a fresh request message per call. The sync-over-async read is gone (`ResponseBodyReader`).
- FluentAssertions is decoupled (`MatchResult`, `ResponseVerifier`, `ConfITAssertionException`).
- `TestFilter` is init-only and `AuthConfig` is pure data. `BuilderExtension` is internal, and `AppLauncherException` has its own file.
- `BaseRequestResponse` was renamed `HttpPayload`. `TestApi` and `MockInteraction` gained members, so that open decision resolved itself.

### Current layout (`*` = internal, `+` = new on 2026-12-24)

```
src/ConfIT/
├── [root]   BaseTest (120 lines, was 447: what a consumer inherits and overrides) · TestPipeline*+ (what happens to one test) ·
│            AttemptRunner*+ (its attempts) · SuiteBootstrapper · BootstrappedSuite · SuiteHooks* · SuiteHookRunner* ·
│            TestSuiteContext · TestFilter · TestDependencyStore · TestRunStatus · ConfITAssertionException
├── Config/      schema (Component/Integration/Startup/Api/Mock/Folder/Filter/Matcher/Hooks) · SuiteConfig (runtime bag)
│   │            · SuiteConfiguration (YAML loader + validation) · Validate*
│   └── AuthProvider/  AuthConfig (schema) · AuthProviders*+ (type → required fields and factory) · Bearer/ApiKey/OAuth2 providers*
├── Contract/    IAuthTokenProvider · ITestOutputLogger · ITestProcessor · ITestProcessorFactory
├── Extension/   SuiteConfigurationExtensions (config → runtime mapper) · JTokenExtensions · StringExtensions   — public
├── Matching/    ResponseVerifier* · ResultMatcher · MatchResult · SemanticMatcherFunc (the delegate) ·
│                SemanticMatcher* (vocabulary) · SemanticChecks*+ · AssertionEvaluator* · AssertionOperators* · JudgedValues*+ ·
│                BodyAligner* · ArrayPairing*+ · MovedElements*+ · FieldPath*+ (the `a__b` rule) · MismatchText*+ ·
│                BodyPresence* · HeaderVerifier* · DeltaFormatter* · MatchSettings* · PatternRules* · DefinitionError*
├── Model/       DSL definition (TestCase, TestApi, MockInteraction, HttpPayload, HttpTestRequest/Response, Matcher, ...)
│                + the response (ActualResponse*+, ResponseDocument*, ResponseHeaders*, ResponseBodyInfo*, ResponseBodyKind*, MediaType*)
│                + JsonText*+ (the shared JSON kernel, moved from Reader/)
├── Reader/      TestReader · TestCaseResolver* · ApiResponseFile*+ (the saved response) · HookFile* · DependencyValidator* ·
│                MatcherSettingsValidator* · YamlConverter*
├── Reporting/   TestResultCollector (collects) · TestResult*+ · SuiteSummary*+ (renders) · TestConsole*+ (one test's output) ·
│                FailureDiagnostics* · TestColor*
├── Runner/      ExecutionPlan* · RequestMethod*+
│   ├── Boot/    AppLauncher · AppLauncherConfig · ReadinessConfig · AppLauncherException · probes*
│   ├── Http/    TestHttpClient · TestSuiteInitializer · ResponseBodyReader* · XmlBodyConverter* · HttpExchange* · HeaderRedactor*
│   └── Mock/    HttpMockServer (162 lines, was 296) · MockPort*+ · MockInteractionRules*+ · MockCallVerifier*+ · CallChecker* ·
│                MockResponseRules* · MockStub* · MockFault* · FaultResponseProvider* · SequencedResponseProvider* · BuilderExtension*
└── Variable/    VariableStore · VariableInjector* · VariableExtractor* · ValueGenerators* · Exception/
```

### Dependency rules (checked by `test/ConfIT.UnitTest/BoundaryTests.cs`, which owns this table)

| Folder | May import from ConfIT |
|--------|------------------------|
| `Model` | nothing |
| `Contract` | `Model` |
| `Variable` | `Model` |
| `Runner.*` | `Model`, `Contract`, `Runner`; `Boot`, `Http` and `Mock` never import each other |
| `Reporting` | `Model`; `Runner.Http` in `FailureDiagnostics` and `TestConsole` only |
| `Matching` | `Model`; `Reporting` in `MismatchText` only |
| `Reader` | `Model`, `Matching` |
| `Config` | `Config.AuthProvider`, `Contract`, `Matching`, `Model`, `Reader`, `Runner.Boot` |
| `Config.AuthProvider` | `Contract` |
| `Extension` | imported by root files only |

Outside the root, only `Reporting` names `TestRunStatus` and only `Extension` names `TestFilter`. No two folders import each other; before the refactor `Reader` and `Matching` did.

```mermaid
graph TD
    Consumers["consumers (example/*)"] --> BaseTest["root: BaseTest"]
    Consumers --> Suite["root: SuiteBootstrapper, SuiteHooks"]
    BaseTest --> Root["root: TestPipeline, AttemptRunner"]
    BaseTest -.->|"Verify and SaveApiResponse, as two delegates"| Root
    Suite -->|"SuiteHookRunner"| Root

    Root --> Extension
    Root --> Config
    Root --> Reader
    Root --> Matching
    Root --> Variable
    Root --> Reporting
    Root --> Runner["Runner (Http, Mock, Boot)"]

    Extension --> Config
    Config --> Reader
    Config -.->|SemanticMatcherFunc| Matching
    Config -.->|ReadinessConfig| Runner
    Reader --> Matching
    Matching -.->|"MismatchText only: colour in failure text"| Reporting
    Reporting -.->|"HttpExchange"| Runner
    Runner --> Contract
    Contract --> Model
    Variable --> Model
    Matching --> Model
    Reader --> Model
    Runner --> Model
    Reporting --> Model
```
Dashed edges are accepted for now. The root files, `Extension`, `Config` and `Contract` also import the leaves directly; those edges are left out for legibility.

### Pipeline as it runs

`BaseTest` is what a consumer inherits: it hands each test to `TestPipeline`, which decides whether it runs, sequences it and records the outcome. `AttemptRunner` owns everything between the first send and an accepted response. A consumer's override of `Execute`, `Verify` or `SaveApiResponse` is still reached: the token `Execute` calls the virtual one, and the pipeline calls the other two through the instance.

1. `TestCaseResolver.FromDefinition` (shape check, file loading, overrides)
2. Skip rules (teardown, `depends`, filter through `TestFilter.Excludes`)
3. `VariableInjector.Inject`, then the suite's matcher defaults
4. Definition checks: `ResponseVerifier.ValidateMatcher`, `MockResponseRules.RejectMockOnlyFields`, `VariableExtractor.ValidatePaths`, `ExecutionPlan.From`
5. `HttpMockServer.Initialize` (each interaction: `MockInteractionRules`, then registered)
6. `ITestProcessor.Before`, then `delayBeforeMs`
7. `AttemptRunner.Run`: send, read, print, `After`, `Verify`, retry; then the mock calls (`HttpMockServer.VerifyAsync`, which uses `MockCallVerifier`), merged into one `ConfITAssertionException`
8. `VariableExtractor.Extract`, then `SaveApiResponse`
9. Record in `TestDependencyStore` and `TestResultCollector`, flush the console, `delayAfterMs`

### Findings of 2026-12-22 and their state

| # | Finding | State on 2026-12-24 |
|---|---------|---------------------|
| 1 | The pipeline is trapped in the consumer base class | **Resolved.** `TestPipeline` runs a test, and `SuiteHookRunner` holds one instead of inheriting `BaseTest`. |
| 2 | Failures are pre-rendered, coloured strings | **Contained, open.** Only `MismatchText` colours text in `Matching`. The public `Failures` lists still carry escape codes. |
| 3 | No reporting seam | **Prepared, open.** Collecting (`TestResultCollector`), data (`TestResult`) and rendering (`SuiteSummary`, `TestConsole`) are separate. There is no reporter interface. |
| 4 | The actual response has no type of its own | **Repaired internally.** `ActualResponse.From` is the one way to build it. The public signatures still pass a `JToken` whose annotation `DeepClone` drops. |
| 5 | `HttpTestResponse` serves as expected response and as mock stub | **Open, breaking.** |
| 6 | Definition validation has no home | **Repaired as far as it should be.** Matcher checks and interaction checks each have one entry point. The rules stay with the class that runs them. |
| 7 | `JsonText` filed under `Reader/` | **Resolved.** |
| 8 | `Config/` is half schema, half runtime | **Partly repaired.** The vocabularies have one home. The auth HTTP clients, the mutable `SuiteConfig` and the `ReadinessConfig` edge remain. |
| 9 | `Extension/` is the new `Util/`, all public | **Mostly repaired.** Two of its five classes are gone; the config mapper and two small public helpers (`ToTestCase`, `ReadJsonResponse`) remain. |
| 10 | The mock server lives per test instance | **Open, maintainer's decision.** |
| 11 | `HttpMockServer` mixes four concerns | **Resolved.** |
| 12 | The root namespace is crowding | **Left alone.** The public types cannot move without a breaking change, and `BoundaryTests` now limits which folders may name a root type. |
| 13 | The public surface is much larger than what consumers use | **Repaired for the helpers.** Eight helper types left the public API in 4.0.0 (breaking, in the upgrade notes). The approved file guards the rest. |

Corrected from the first version of this map: `BodyAligner` never used `TestColor` (only an unused import); four `Matching` files used `JsonText`, not five; moving the response types to `Runner/Http` would have added two dependencies on `Runner`, so they stay in `Model`; the component and integration config duplicated their vocabularies, not their validation.

### Open structural items

| Item | Why it waits |
|------|--------------|
| Structured failures (path, expected, actual), then a reporter interface | The base for graphical reporting. Changes what the public `Failures` lists hold. |
| Splitting `HttpTestResponse` into expected response and stub response | Not unanimous. `delayMs`, `fault` and `contentType` are new since 3.2.0, so the split costs least before 4.0.0 is released. |
| `SuiteConfig` → internal, and the rest of `Extension/` | Breaking: `SuiteConfig` is in `TestSuiteContext`, in the 6-parameter constructor kept for existing fixtures and in a protected field of `BaseTest`. The examples no longer need it: all three start from `SuiteBootstrapper`. |
| Suite-scoped mock server | Changes what parallel test classes may do. |
| One port helper for `AppLauncher` and `MockPort` | The two checks differ on purpose (`ReuseAddress`). |

---

## Recommended Direction

**Style: restore original intent.** No formal pattern imposed. The goal is a clean pipeline where each stage is legible, testable, and in the right place.

### Target pipeline (the governing idea)

```
YAML/JSON file
  → TestReader.GetTestsForAFolder()    [Reader/]
  → TestCaseResolver.Resolve()         [Reader/]   ← new
  → VariableInjector.Inject()          [Variable/]
  → TestHttpClient.Execute()           [Runner/Http/]
  → ResultMatcher.Match()              [Matching/]
  → VariableExtractor.Extract()        [Variable/]
  → TestResultCollector.Record()       [Reporting/]
```

Each arrow is a pure transform or a bounded side-effect. `BaseTest.RunTest()` becomes the coordinator of this pipeline, not the implementation of it.

### Target folder structure

```
src/ConfIT/
├── GlobalUsings.cs
│
├── [root — consumer surface only]
│   ├── BaseTest.cs
│   ├── TestFilter.cs
│   └── TestRunStatus.cs
│
├── Config/                              # YAML loading — future primary entry point
│   ├── SuiteConfiguration.cs            # Public: LoadComponent(), LoadIntegration()
│   ├── SuiteConfig.cs                   # Internal adapter target (heading toward internal)
│   ├── ComponentConfig.cs               # split from DTO.cs
│   ├── IntegrationConfig.cs             # split + rename from IntegrationEnvironmentConfig
│   ├── StartupConfig.cs                 # split from DTO.cs
│   ├── ApiConfig.cs                     # split from DTO.cs
│   ├── MockConfig.cs                    # split from DTO.cs
│   ├── FolderConfig.cs                  # split from DTO.cs
│   ├── FilterConfig.cs                  # split from DTO.cs
│   ├── Validate.cs                      # internal
│   └── Auth/
│       ├── AuthConfig.cs                # pure data, no ValidateAuth()
│       ├── BearerAuthTokenProvider.cs
│       ├── ApiKeyAuthTokenProvider.cs
│       └── OAuth2ClientCredentialsProvider.cs
│
├── Model/                               # Test definition model — used by everyone
│   ├── TestCase.cs                      # pure data, no Initialize()
│   ├── ApiInteraction.cs                # pure data, no Initialize()
│   ├── TestApi.cs                       # [open decision — see Bucket 2]
│   ├── MockInteraction.cs               # [open decision — see Bucket 2]
│   ├── HttpTestRequest.cs               # pure data
│   ├── HttpTestResponse.cs              # pure data
│   ├── TestMock.cs
│   ├── Matcher.cs
│   └── BaseRequestResponse.cs           # pure data, no Initialize() / ApplyOverride()
│
├── Contract/                            # Consumer extension points (unchanged)
│   ├── IAuthTokenProvider.cs
│   ├── ITestOutputLogger.cs
│   ├── ITestProcessor.cs
│   └── ITestProcessorFactory.cs
│
├── Matching/                            # Response validation subsystem
│   ├── SemanticMatcherFunc.cs           # delegate lives with its users
│   ├── SemanticMatcher.cs
│   ├── ResultMatcher.cs
│   ├── MatchResult.cs                   # future: decouple from FluentAssertions
│   └── DeltaFormatter.cs
│
├── Reporting/                           # Output and suite summary — room to grow
│   ├── TestResultCollector.cs
│   └── TestColor.cs
│
├── Variable/                            # Cross-test variable system (unchanged)
│   ├── VariableStore.cs
│   ├── VariableInjector.cs
│   ├── VariableExtractor.cs
│   └── Exception/
│       ├── AmbiguousVariableException.cs
│       ├── UndefinedVariableException.cs
│       └── VariableCollisionException.cs
│
├── Reader/                              # Test file loading, parsing, hydration
│   ├── TestReader.cs
│   ├── TestCaseResolver.cs              # new — owns file I/O and Override merging
│   ├── YamlConverter.cs
│   └── DependencyValidator.cs
│
├── Runner/                              # Execution infrastructure (was Server/)
│   ├── Http/
│   │   ├── TestHttpClient.cs
│   │   └── TestSuiteInitializer.cs
│   ├── Mock/
│   │   ├── HttpMockServer.cs
│   │   └── BuilderExtension.cs         # internal after Bucket 1
│   └── Boot/
│       ├── AppLauncher.cs
│       ├── AppLauncherConfig.cs
│       ├── AppLauncherException.cs      # split out
│       ├── ReadinessConfig.cs
│       ├── HttpReadinessProbe.cs
│       └── TcpReadinessProbe.cs
│
└── Extension/                           # Public extension methods
    ├── SuiteConfigurationExtensions.cs
    ├── JTokenExtensions.cs
    ├── DictionaryExtensions.cs
    ├── ListExtensions.cs
    └── StringExtensions.cs
```

### Target dependency direction

```mermaid
graph TD
    BaseTest --> Runner
    BaseTest --> Matching
    BaseTest --> Variable
    BaseTest --> Model
    BaseTest --> Reporting

    Reader --> Model
    Runner --> Model
    Runner --> Config
    Runner --> Contract
    Matching --> Model
    Variable --> Model

    Config --> Auth
    Extension --> Config
    Extension --> Model
    Extension --> Contract
    Extension --> Runner

    style Reporting fill:#6f9
    style Matching fill:#6f9
    style Model fill:#6f9
    style Reader fill:#6f9
```

---

## Gap Assessment

### Must change — structural moves to reach target
- `Server/` → `Runner/` (rename)
- `Server/Dto/` → `Model/` (top-level)
- `Util/` → dissolve into `Matching/`, `Reader/`, `Reporting/`
- `Config/DTO.cs` → 7 individual files
- `SemanticMatcherFunc` → `Matching/`
- `TestResultCollector` → `Reporting/`
- `BaseTest.Config` static → instance field
- `BaseRequestResponse.Initialize()` → extract to `TestCaseResolver`
- `TestHttpClient` → `HttpRequestMessage` per call
- Fix sync-over-async in `BaseTest.RunTest`

### Should change — worth doing while the work is open
- `TestFilter` setters → `IReadOnlyList<string>` (no reason for mutability after construction)
- `AuthConfig.ValidateAuth()` → move into `SuiteConfiguration` validation
- `BuilderExtension` → `internal`
- `AppLauncherException` → own file, split from `Contract.cs`
- `Constant/EnvironmentKeys` → dissolve folder, inline constant
- `TestSuiteContext` record → reduce `BaseTest` constructor from 6 params

### Explicitly defer — not now
- `SuiteConfig` → `internal`: wait until all examples use the YAML path
- `FluentAssertions` decoupling via `MatchResult`: plant the type in Bucket 4, full migration later
- `TestApi`/`MockInteraction` empty class decision: surface as decision point in Bucket 2 — needs deliberate call before acting
- Singleton replacement: **explicitly out of scope** — zero-ceremony fixture is a design value

### Leave alone — already correct, do not touch
- `Variable/` subsystem — well-scoped, clean boundaries
- `Contract/` — thin but intentional; four clean interfaces
- `SuiteConfiguration.LoadComponent/LoadIntegration()` — the right public API shape
- `AppLauncher` internals — solid implementation, no structural issues
- `VariableStore`/`TestDependencyStore` singletons — design value, not a gap

---

## Transformation Buckets (First Moves)

The transformation is sequenced so each bucket leaves the codebase **shippable**: all tests pass, library compiles, example projects work. No half-done states. Each bucket is its own PR.

---

### Bucket 1 — Structural Skeleton
**Theme:** Move files to where they belong. Zero logic changes, zero behavior changes, zero public API changes. This is the map before any terrain is reshaped.

**Why first:** Every subsequent bucket works in the right namespace. A reviewer can see "this is where things belong" before any logic is touched. If something breaks after Bucket 1, it is a namespace reference — easy to diagnose.

**Tasks:**

| # | Task | Detail |
|---|------|--------|
| 1.1 | Rename `Server/` → `Runner/` | Move `Server/Http/` → `Runner/Http/`, `Server/Boot/` → `Runner/Boot/`, `Server/Mock/` → `Runner/Mock/`. Update all `namespace` declarations and `using` directives throughout. |
| 1.2 | Promote `Server/Dto/` → `Model/` | Move all files to top-level `Model/`. Update namespace from `ConfIT.Server.Dto` → `ConfIT.Model`. Update all `using` references. |
| 1.3 | Dissolve `Util/` | `ResultMatcher`, `SemanticMatcher`, `DeltaFormatter` → new `Matching/` (`ConfIT.Matching`). `TestReader`, `YamlConverter`, `DependencyValidator` → new `Reader/` (`ConfIT.Reader`). `TestColor` → new `Reporting/` (`ConfIT.Reporting`). |
| 1.4 | Move `SemanticMatcherFunc.cs` | Root namespace → `Matching/`. Namespace: `ConfIT.Matching`. |
| 1.5 | Move `TestResultCollector.cs` | Root namespace → `Reporting/`. Namespace: `ConfIT.Reporting`. |
| 1.6 | Split `Config/DTO.cs` | One file per type: `ComponentConfig.cs`, `StartupConfig.cs`, `ApiConfig.cs`, `MockConfig.cs`, `FolderConfig.cs`, `FilterConfig.cs`. Rename `IntegrationEnvironmentConfig` → `IntegrationConfig` in a new `IntegrationConfig.cs`. All stay in `ConfIT.Config`. |
| 1.7 | Dissolve `Constant/` | Move `EnvironmentKeys.TestEnvironment` constant inline into `SuiteConfiguration.cs` as a `private const`. Delete the folder. |
| 1.8 | Split `Server/Boot/Contract.cs` | `AppLauncherException` → its own `Runner/Boot/AppLauncherException.cs`. `IReadinessProbe` → stays `internal`; move declaration into `Runner/Boot/IReadinessProbe.cs`. |
| 1.9 | `BuilderExtension` → `internal` | Change `public static class BuilderExtension` → `internal static class BuilderExtension`. No functional change. |
| 1.10 | Update `GlobalUsings.cs` | Remove `global using ConfIT.Config` (now that `SuiteConfig` is not needed everywhere globally). Add targeted `using` in files that need it. |

**Verification:**
- `make unit` passes — all unit tests green
- `make component` passes — example component tests compile and run
- No consumer-visible namespace changed (`ConfIT.Model` is internal to the library; public types like `TestCase`, `Matcher` were in `ConfIT.Server.Dto` — this IS a namespace change for any consumer who referenced that namespace. See note below.)

> **Note on `ConfIT.Server.Dto`:** This namespace is technically public (the types are `public class`). Any consumer who wrote `using ConfIT.Server.Dto;` explicitly will get a compile error after Bucket 1. In practice, consumers access these types via `ITestProcessor.Before(TestApi api)` and the `JToken.ToTestCase()` extension — they rarely write the `using` explicitly. This should be called out in the release notes as a namespace change requiring a minor version bump.

**Tests:** No new tests written in Bucket 1. Run full suite to confirm no regression.

---

### Bucket 2 — Clean Data Model
**Theme:** Make `TestCase` and its sub-types genuinely inert data carriers. File I/O and Override merging move into a new `TestCaseResolver`. The pipeline gains its first explicit, testable transform stage.

**Why second:** Bucket 1 created `Model/` and `Reader/` — the right homes for what Bucket 2 produces. DTOs belong in `Model/` with no side effects. The resolver belongs in `Reader/` because loading test definitions is a reader concern.

**What changes in the pipeline:**
```
Before:
  token.ToTestCase(requestFolder, responseFolder)
    → .ToObject<TestCase>()
    → .Initialize()    ← disk I/O + mutation buried here

After:
  token.ToObject<TestCase>()              ← pure deserialization
  TestCaseResolver.Resolve(raw, ...)      ← explicit disk I/O, returns new instance
```

`JTokenExtensions.ToTestCase()` changes internally to call `TestCaseResolver.Resolve()`. Consumer call sites are unchanged.

**Tasks:**

| # | Task | Detail |
|---|------|--------|
| 2.1 | Create `Reader/TestCaseResolver.cs` | `public static class TestCaseResolver` with `Resolve(TestCase raw, string requestFolder, string responseFolder) → TestCase`. Logic: deep-clone raw (via `JsonConvert` as today, or explicit copy), load `BodyFromFile` for `api.request` and `api.response` from their respective folders, load `BodyFromFile` for each mock interaction request/response, apply `Override` merge after loading. Returns a fully hydrated `TestCase`. |
| 2.2 | Strip `BaseRequestResponse` | Remove `Initialize(string folder)` and `ApplyOverride(JToken payload)`. Class becomes a pure property bag. |
| 2.3 | Strip `ApiInteraction` | Remove `Initialize(string requestFolder, string responseFolder)`. Pure data. |
| 2.4 | Strip `TestCase` | Remove `Initialize(string requestFolder, string responseFolder)`. Pure data. |
| 2.5 | Update `JTokenExtensions.ToTestCase()` | Change implementation to: `jToken.ToObject<TestCase>()` → `TestCaseResolver.Resolve(raw, requestFolder, responseFolder)`. Method signature unchanged — consumers unaffected. |
| 2.6 | Open decision: `TestApi` / `MockInteraction` | Both are empty classes extending `ApiInteraction`. **Option A:** fold both into `ApiInteraction` (rename `ApiInteraction` → `TestApi`; `MockInteraction` becomes an alias or is removed). `ITestProcessor.Before(TestApi)` signature preserved. **Option B:** keep as named markers — document they are intentional type identifiers. Resolve this decision before executing 2.6. |
| 2.7 | `TestFilter` → immutable | `Tags` and `TestNames`: `public List<string> { get; set; }` → `public IReadOnlyList<string> { get; init; }`. Factory methods already set these once; no logic changes needed. |

**Verification:**
- `make unit` and `make component` pass
- Consumer call sites (`test.ToTestCase(...)`) compile and behave identically
- `BaseTest.RunTest` references `TestCaseResolver.Resolve()` (or the updated `ToTestCase()`) — verify the hydrated case looks the same as before

**New unit tests (write alongside Task 2.1):**

```
TestCaseResolver tests:
  Resolve_WithBodyFromFile_LoadsBodyFromDisk
  Resolve_WithBodyAndBodyFromFile_FileWins
  Resolve_WithOverride_MergesOnTopOfFile
  Resolve_WithNoBodyFromFile_LeavesBodyAsIs
  Resolve_MockInteractions_HydratesEachInteraction
  Resolve_FileNotFound_ThrowsWithUsefulMessage
  Resolve_NullRaw_ThrowsArgumentNull
```

These are pure unit tests — no HTTP, no WireMock, just files and JSON.

---

### Bucket 3 — Execution Pipeline Hardening
**Theme:** Fix the thread-safety issues in `BaseTest` and `TestHttpClient`. Introduce `TestSuiteContext` to reduce constructor noise. Fix the async bug. The pipeline is now clean end-to-end.

**Why third:** The data model is inert (Bucket 2). The pipeline in `BaseTest.RunTest` now reads: raw → resolved → injected → executed. Bucket 3 hardens the execution half of that chain.

**Tasks:**

| # | Task | Detail |
|---|------|--------|
| 3.1 | `BaseTest.Config` static → instance | Change `protected static SuiteConfig Config` → `protected readonly SuiteConfig _config`. Update all references inside `BaseTest` from `Config.X` → `_config.X`. |
| 3.2 | Introduce `TestSuiteContext` | New `public sealed record TestSuiteContext(TestHttpClient HttpClient, SuiteConfig Config, ITestProcessorFactory? ProcessorFactory, TestFilter? Filter, TestResultCollector? ResultCollector)` in root namespace. |
| 3.3 | Update `BaseTest` constructor | From 6-param to `protected BaseTest(TestSuiteContext context, ITestOutputLogger logger)`. Unpack context fields into instance fields inside the constructor. |
| 3.4 | Update example projects | `User.ComponentTests` and `User.IntegrationTests` fixtures pass a `TestSuiteContext` instead of individual args. This is the consumer-facing change — example projects are the migration guide. |
| 3.5 | Fix sync-over-async | `BaseTest.RunTest:115`: `response.Content.ReadAsStringAsync().Result` → `var content = await response.Content.ReadAsStringAsync()` then `JToken.Parse(content)`. |
| 3.6 | Fix `TestHttpClient` header mutation | Replace `_client.DefaultRequestHeaders.Clear()` + loop with building a fresh `HttpRequestMessage` per call. Auth header and custom headers set on the message, not the client. Use `_client.SendAsync(request)` instead of method-specific helpers. |
| 3.7 | `AuthConfig` → pure data | Remove `ValidateAuth()` from `AuthConfig`. Move its validation logic into `SuiteConfiguration.ValidateComponent()` and `ValidateIntegrationEnv()` directly. `AuthConfig` becomes a property bag. |
| 3.8 | `SuiteConfig` — signal direction | Add XML doc: `/// <remarks>Infrastructure config bag. For new suites, prefer <see cref="SuiteConfiguration.LoadComponent"/>.</remarks>`. No visibility change yet. |

**Verification:**
- `make unit`, `make component`, `make integration` all pass
- Example projects compile with the new constructor signature
- Two concurrent `Execute()` calls on the same `TestHttpClient` do not corrupt headers (testable with a simple parallel Task.WhenAll test)

**New unit tests:**

```
TestHttpClient tests:
  Execute_SetsAuthHeader_OnRequestNotOnClient
  Execute_CustomHeaders_SetPerRequest
  Execute_ConcurrentExecute_HeadersNotCorrupted

BaseTest context tests:
  Constructor_ConfigField_IsInstanceScoped (verifying Config is not static)
```

---

### Bucket 4 — API Surface Polish + Long-term Signals
**Theme:** Tidy the public surface. Plant structural markers for where the library is heading (reporting growth, FluentAssertions decoupling). No urgent fixes — all of this lands on stable ground after the heavy lifting.

**Why fourth:** Purely polish and direction-setting. Nothing in Bucket 4 is a prerequisite for anything else. Doing it last means it lands on a clean foundation.

**Tasks:**

| # | Task | Detail |
|---|------|--------|
| 4.1 | Introduce `MatchResult` | New `internal sealed record MatchResult(bool Passed, string? Description)` in `Matching/`. Not yet used — just plants the type. |
| 4.2 | Migrate matchers to return `MatchResult` | `ResultMatcher.MatchResponseBody()` and `SemanticMatcher.Apply()` return `MatchResult` instead of calling `.Should()` directly. `BaseTest.Verify()` receives `MatchResult` and owns the `false.Should().BeTrue()` call. FluentAssertions stays but is pushed to the boundary. |
| 4.3 | Rename `Extension/SuiteConfigurationExtensions` | Evaluate whether this should become a `ConfigurationMapper` static class (clearer intent) or stay as extension methods. Either way, document its role: "Adapts YAML-loaded config objects into library runtime types." |
| 4.4 | `BaseRequestResponse` rename | Current name sounds like it is both a request and response. Candidates: `HttpPayload`, `MessagePayload`. Choose one, apply across `Model/`. |
| 4.5 | Reporting extensibility marker | Add `ITestReporter` interface skeleton to `Reporting/` as an `internal` draft — documents where graphical/external reporting will plug in. Not wired up yet. |

**Verification:**
- All tests pass
- No public API changed (all Bucket 4 changes are internal or additive)

**New unit tests:**

```
MatchResult tests:
  MatchResponseBody_Returns_PassedResult_OnMatch
  MatchResponseBody_Returns_FailedResult_WithDescription_OnMismatch
  SemanticMatcher_Apply_Returns_PassedResult_OnValidUuid
  SemanticMatcher_Apply_Returns_FailedResult_WithMessage_OnInvalid
```

---

## Decision Log

| Decision | Status | Answer |
|----------|--------|--------|
| `Contract/` vs `Abstractions/` | ✅ resolved | Keep `Contract/` |
| Singletons: inject vs keep | ✅ resolved | Keep singletons — zero-ceremony is a design value |
| YAML vs manual config: future direction | ✅ resolved | YAML is the destination; `SuiteConfig` heads toward internal |
| `TestCaseResolver` as first move or direction | ✅ resolved | First move — Bucket 2 |
| `TestApi`/`MockInteraction` empty classes | ✅ resolved | Kept: both gained members of their own |
| `SuiteConfig` → `internal` timing | 🔲 open | The examples have migrated, so the condition is met; what is left is the breaking change itself |
| A mock's request body: pattern or exact text | ✅ resolved 2026-12-24 | Exact, as the documents always said; a behaviour change in 4.0.0 |
| Helpers with no consumer on the public API | ✅ resolved 2026-12-24 | Internal in 4.0.0; `PublicApi.approved.txt` guards the surface |
| `MockResponse` split from `HttpTestResponse` | 🔲 open | The three reviewers did not agree; the maintainer decides before 4.0.0 is released |

---

## Progress Log

- **2026-12-24** — Refactor of `src/ConfIT` and its unit tests on the branch `refactor/clean-boundaries`, reviewed by an architect, a principal engineer and a staff engineer (agent roles), who had to agree on each step; `example/` was not touched. Structure: `TestPipeline`, `AttemptRunner`, `TestConsole`, `SuiteSummary`, `TestResult`, `AuthProviders`, `RequestMethod`, `SemanticChecks`, `FieldPath`, `MovedElements`, `ArrayPairing`, `MismatchText`, `JudgedValues`, `ActualResponse`, `MockPort`, `MockInteractionRules`, `MockCallVerifier` and `ApiResponseFile` each took one job out of a larger class; `JsonText` moved to `Model/`; `ITestReporter` deleted. Guards: the public API is pinned by an approved file, the folder rules by `BoundaryTests`, and the unit tests follow the source folders. Changes a consumer can see: eight helper types left the public API, and a mock's request body is compared exactly (it was read as an unanchored regular expression). Dependencies: `YamlDotNet` 18.1.2 and two direct references that lift vulnerable versions `WireMock.Net` brings in. The library compiles without nullable warnings.
  Around the library: `make build` fails on a new library warning; `make services-start` keeps the services' logs and stops what it started; `tools/check-testcases.py` reads YAML as ConfIT does, checks more of what ConfIT rejects and has its own tests (`make tools.check`, part of `make ci`); the documents were checked against the code page by page.

- **2026-12-22** — Staleness revisit (last agreement 2026-06-06; ~55 → ~110 files). Re-scanned Current Architecture: June buckets 1–4 largely done; second-wave drift found in the seams — pipeline trapped in `BaseTest` (`SuiteHookRunner : BaseTest`), ANSI-rendered string failures (Matching → `TestColor`), unwired reporting seam, untyped actual response, `HttpTestResponse` serving test and stub roles, scattered definition validation, `JsonText` misfiled in `Reader/`, `Config/` mixing schema and runtime, `Extension/` as the new `Util/`, per-test mock server lifecycle, stale unit-test layout. Current Architecture and later phases set to in-progress pending confirmation.

- **2026-11-24** — MOCK-002: mock responses can wait (`delayMs`), break the connection (`fault`) and carry a text or XML body (`bodyText`, `contentType`). Verified against the real WireMock.Net 2.8.0 engine first: its built-in fault types answer a normal 200 (an empty body, or garbage bytes), so faults are an internal `FaultResponseProvider` behind the same `IResponseProvider` seam as the sequencer, which aborts the connection through the `HttpContext` it is handed (OS-independent, because the web server owns the abort). `MockResponseRules` holds the value and combination rules (run when the mock is registered) and the mock-only-field check on `api.response` (run when the test starts); the fault names live in a dictionary the checker reads. The JSON `Content-Type` default now applies only when neither `contentType` nor the stub's own header sets one.

- **2026-11-24** — MOCK-001: `HttpMockServer` registers one WireMock mapping per interaction under a guid it defines (a `SequencedResponseProvider` with an atomic counter when `responses` is used, instead of WireMock scenarios) and keeps a `MockStub` registry; `CallChecker` turns the server's log entries (`MappingGuid`, `PartialMappingGuid`) into count and unmatched-request failures. Mock verification runs once after the attempt loop (`BaseTest.SendVerifyAndCheckMocks`), so a retry cannot satisfy a `verify` count, and its failures merge after the response failures into the one `ConfITAssertionException`. `HttpMockServer`'s public surface is unchanged; hydration (`TestCaseResolver`) and injection (`VariableInjector`) handle every `responses` entry and `verify.body`/`headers`. Pipeline order is now: … → [send → read → verify] → mock verification → extract → save → record → `delayAfterMs`.

- **2026-11-24** — FLOW-006: `BaseTest.RunTest` stays the coordinator; the attempt loop is the private `SendUntilVerified` (one pass without `api.retry`), the per-test settings are validated once by the internal `Runner/ExecutionPlan.From` before any request, `TestHttpClient` gained an internal per-attempt timeout overload (our own cancellation becomes a `TimeoutException` naming `api.request.timeoutMs`; the HttpClient's own timeout is untouched), and `HttpExchange.Reset()` keeps the failure report on the last attempt. Pipeline order is now: skip checks → inject + validate (specs and `ExecutionPlan`) → mocks → `Before` → `delayBeforeMs` → [send → read → verify (+ `Log`/`After` once, for the attempt that ends the loop)] → extract → save → record → `delayAfterMs`. No `BaseTest` constructor or protected-surface change.

- **2026-11-23** — FLOW-003: `teardown:` (a file's cleanup steps, reserved top-level key) and suite hooks (`<section>.hooks.setup`/`teardown`). `TestReader` compiles a file's steps into ordinary 3-column rows marked `$teardown`/`$teardownFor`, so consumers' `[MemberData]` classes run them unchanged; `BaseTest.Execute` applies the rules (skip when no file test ran, bypass the filter, skip rather than fail on an undefined variable). Hook files are loaded and validated before any infrastructure starts (`Reader/HookFile`); `SuiteHooks` runs them through an internal `SuiteHookRunner : BaseTest` on a thread-pool thread (an xUnit fixture constructor's synchronization context would deadlock an awaited pipeline) and disposes it at once so a mock port is free; `BootstrappedSuite.AbortStartup` unwinds a failed setup and `Dispose` runs the teardown hook before the summary and the infrastructure. No `BaseTest` constructor or protected-surface change.

- **2026-11-23** — FIX-003: the matching core no longer calls FluentAssertions (item 13 above is resolved). `Matching/ResponseVerifier` is the single verification path; it returns every failure as text and `BaseTest.Verify` throws one `ConfITAssertionException`. `ResultMatcher` and `SemanticMatcher.Evaluate` work on copies. The library references no assertion library; `tools/check-package.sh` (`make pack.check`) keeps it that way.

- **2026-06-06** — Full scan conducted. Four-act interview completed (Q1: YAML future, Q2: reporting/OpenAPI, Q3: singletons stay). Cross-referenced with external model analysis — 6 net-new findings incorporated (async bug, `TestFilter` mutability, `BuilderExtension` visibility, `TestHttpClient` header mutation, `TestCaseResolver` pattern, FluentAssertions coupling). Current architecture agreed. Recommended direction agreed. Four-bucket transformation plan agreed. Insights document written.
