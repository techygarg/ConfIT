---
feature: Always-Run Teardown and Suite Hooks
requirement_doc: .lattice/requirements/features/flow-003-teardown-and-suite-hooks.md
created: 2026-11-23
status: complete
---

# FLOW-003 — Always-Run Teardown and Suite Hooks

> A file's `teardown:` steps run after its tests whenever at least one of them ran, whatever the filter says; `hooks.setup` and `hooks.teardown` in `suite.config.yaml` name DSL files that run before the suite's first test and when the suite is disposed.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 11 and §3.4 ("compile early, resolve late"). This is the run's highest-risk design; the roadmap's partial-delivery valve (ship file-level teardown only if suite hooks need changes to `BaseTest`'s protected surface or to consumer fixtures) is **not** triggered: both halves fit inside the library without touching either.

## Design: Level 1 -- Capabilities

Taken from [flow-003-teardown-and-suite-hooks.md](../requirements/features/flow-003-teardown-and-suite-hooks.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `TestCase.Teardown` / `TeardownFor` | modified, public | `Model/TestCase.cs` | Markers `$teardown` and `$teardownFor` the reader sets on a teardown step; never authored | `Depends`, `Tags` |
| `TestReader` | modified | `Reader/TestReader.cs` | Treats `teardown` as reserved; appends its steps after the file's tests as ordinary 3-column rows, marked; hands tests and steps to the dependency validator | `GetTestsFromParsedFile` |
| `TestDependencyStore.HasRun` | modified | `TestDependencyStore.cs` | Whether any of the named tests passed or failed | `CheckPrerequisites` |
| `BaseTest` | modified | `BaseTest.cs` | A marked step: skipped when none of its file's tests ran, bypasses the filter, skipped (not failed) on an undefined variable | `Execute`, `RunTest` |
| `HooksConfig` + config classes | new / modified | `Config/HooksConfig.cs`, `ComponentConfig.cs`, `IntegrationConfig.cs`, `SuiteConfiguration.cs` | `<section>.hooks.setup` / `.teardown`: a DSL file path each | `folders`, `matcher` |
| `HookFile` | new, internal | `Reader/HookFile.cs` | Loads and validates a hook file (exists, parses, every step has `api`, `depends` earlier steps) naming the config key and the file in an error | `TestReader` parsing, `DependencyValidator` |
| `SuiteHookRunner` | new, internal | `SuiteHookRunner.cs` | A `BaseTest` built from the suite context with no filter, that runs a hook's steps through the real pipeline | `PipelineHarness` pattern |
| `SuiteHooks` | new, internal | `SuiteHooks.cs` | Owns the loaded hook files and the suite context; `RunSetup` and `RunTeardown`, each creating and disposing a runner | — |
| `BootstrappedSuite` | modified | `BootstrappedSuite.cs` | Runs the teardown hook in `Dispose` before the summary and before infrastructure; internal `AbortStartup` for a failed setup | existing `Dispose` |
| `SuiteBootstrapper` | modified | `SuiteBootstrapper.cs` | Loads hook files before any infrastructure starts; runs setup after the suite is built; aborts startup on failure | the three `ForX` methods |
| Checker | modified | `tools/check-testcases.py` | Accepts `teardown:` blocks and hook files | its per-file structure check |

Challenged and rejected: a public step-runner API (the roadmap's open question; out of scope, answered "not yet"); a file-level `setup:` (dropped by the spec); a new row column or a new row type (rows must stay 3-column, so the marker travels inside the step); running hooks from the test class fixture (consumer code, and the spec forbids fixture changes).

```mermaid
graph TD
    TestReader --> DependencyValidator
    TestReader -->|marks steps| TestCase
    BaseTest --> TestDependencyStore
    SuiteBootstrapper --> HookFile
    SuiteBootstrapper --> SuiteHooks
    SuiteHooks --> SuiteHookRunner
    SuiteHookRunner --> BaseTest
    BootstrappedSuite --> SuiteHooks
```

## Design: Level 3 -- Interactions

**File-level teardown**

```mermaid
sequenceDiagram
    participant R as TestReader
    participant X as xUnit theory
    participant B as BaseTest
    R->>X: rows: tests, then teardown steps marked {$teardown, $teardownFor = the file's test names}
    X->>B: Execute(test) ... Execute(test)
    X->>B: Execute(step)
    B->>B: none of $teardownFor passed or failed? record Skipped (no test of this file ran), stop
    B->>B: depends not met? record Skipped with the reason, stop (filter is not consulted)
    B->>B: inject variables; undefined variable? record Skipped naming it, stop
    B->>B: run the step; a failure is its own Failed row, later steps still run
```

**Suite hooks**

```mermaid
sequenceDiagram
    participant F as fixture
    participant S as SuiteBootstrapper
    participant H as SuiteHooks
    participant Q as BootstrappedSuite
    F->>S: ForComponent / ForCommand / ForIntegration
    S->>S: load config, load + validate hook files (nothing started yet)
    S->>S: start infrastructure, build the suite
    S->>H: RunSetup (thread-pool thread; runner created, steps run, runner disposed)
    alt a step fails
        S->>Q: AbortStartup — dispose infrastructure, print summary, skip the teardown hook
        S-->>F: throws, naming hooks.setup, the file and the step
    else
        S-->>F: suite
    end
    F->>Q: Dispose (after the last test)
    Q->>H: RunTeardown — steps marked as teardown; failures become rows, none is thrown
    Q->>Q: summary, then infrastructure, then the owned HTTP client
```

Rules:
1. **`teardown` is a mapping** of step name to step (the same DSL as a test), run in definition order. A top-level `teardown` whose value has an `api` key is a test with the reserved name and is rejected at load, naming the file.
2. **Rows stay `(name, token, fileName)`**: a step is a JObject carrying `$teardown: true` and `$teardownFor: [test names of the file]`; those two properties deserialize into `TestCase.Teardown` and `TeardownFor`. An existing `[MemberData]` class runs the rows with no change.
3. **A step's `depends`** may name the file's tests and earlier steps; the load-time validator receives tests then steps in order, so forward references are rejected as for tests.
4. **Skips, not failures, for missing data**: an undefined variable in a teardown step records `Skipped` with the exception's message; an ambiguous variable still fails (a real definition problem).
5. **Hook files** are paths relative to the output folder (the working directory of a test run), outside the folder `TestReader` scans. Setup steps run unmarked (an undefined variable fails the setup); teardown-hook steps are marked as teardown steps (skip on missing data) with no `$teardownFor`, so they always run.
6. **The runner** has the suite's HTTP client, config and result collector but no filter, so hook rows land in the summary; it is disposed as soon as its steps finish, which frees a mock server's port before any test class constructs its own.
7. **Threading**: hooks run on a thread-pool thread and are awaited synchronously, because a fixture constructor runs under xUnit's synchronization context and an `await` that resumes on it would deadlock.
8. **Manual wiring** (no `SuiteBootstrapper`) gets file-level teardown only: nothing creates or owns hooks there.
9. **Setup failure**: the first failing step stops setup; the suite aborts startup (infrastructure disposed in every mode, the teardown hook not run) and the bootstrapper throws an error naming `hooks.setup`, the file and the step, with the step's failure as the inner exception.
10. **Teardown-hook failure** is recorded as a `Failed` row and printed; `Dispose` does not throw and the service is still stopped.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;
public class TestCase
{
    [JsonProperty("$teardown")]    public bool Teardown { get; set; }
    [JsonProperty("$teardownFor")] public List<string>? TeardownFor { get; set; }
}

namespace ConfIT;
public sealed class TestDependencyStore { internal bool HasRun(IEnumerable<string> testNames); }   // any Passed or Failed

namespace ConfIT.Config;
public sealed class HooksConfig { public string? Setup { get; set; } public string? Teardown { get; set; } }
public sealed class ComponentConfig   { public HooksConfig? Hooks { get; set; } }
public sealed class IntegrationConfig { public HooksConfig? Hooks { get; set; } }

namespace ConfIT.Reader;
internal static class HookFile
{
    /// <exception cref="InvalidDataException">missing file, unparsable, a step without `api`, or a bad `depends`; the message names the config key and the file</exception>
    internal static IReadOnlyList<(string Name, JToken Token)> Load(string? path, string configKey, bool markAsTeardown);
}

namespace ConfIT;
internal sealed class SuiteHooks
{
    internal SuiteHooks(TestSuiteContext context, IReadOnlyList<(string, JToken)> setup, IReadOnlyList<(string, JToken)> teardown, string? setupFile, string? teardownFile);
    internal void RunSetup();                         // throws InvalidOperationException naming hooks.setup, the file and the step
    internal void RunTeardown();                      // never throws
}
public sealed class BootstrappedSuite { internal void AbortStartup(); }   // disposes without the teardown hook
```

`suite.config.yaml`:

```yaml
integration:
  local:
    api:
      url: http://localhost:5170
    hooks:
      setup: Hooks/setup.yaml        # a DSL file: steps run in order before the first test
      teardown: Hooks/teardown.yaml  # run at disposal, before the summary, while the service is still up
```

```yaml
CreateUser:
  api: ...
GetUser:
  depends: [CreateUser]
  api: ...
teardown:
  DeleteUser:
    depends: [CreateUser]
    api:
      request: { method: DELETE, path: "/api/user/{{userId}}" }
      response: { statusCode: 204 }
  GetDeletedUser:
    depends: [DeleteUser]
    api:
      request: { method: GET, path: "/api/user/{{userId}}" }
      response: { statusCode: 404, body: {...} }
```

Failure and skip texts: `hooks.setup step 'CreateSuiteUser' in 'Hooks/setup.yaml' failed: <the step's message>`; `'hooks.setup' names 'Hooks/setup.yaml', which does not exist (looked in <full path>)`; `'teardown' is a reserved key in '<file>': it holds a file's teardown steps — rename the test`; skip reasons: `no test of this file ran`, `prerequisite 'X' failed`, the undefined-variable message.

Every Level 3 interaction maps to a Level 4 interface; each interface is owned by one Level 2 component.

## Design Summary

**Components and locations:** the `TestCase` markers, `TestReader` (reserved key, rows, validator input), `TestDependencyStore.HasRun`, `BaseTest` (teardown rules), `HooksConfig` and config classes, `HookFile`, `SuiteHookRunner`, `SuiteHooks`, `BootstrappedSuite` (teardown at dispose, `AbortStartup`), `SuiteBootstrapper` (early validation, setup), checker.

**Key contracts:** `teardown` mapping with marked rows; `<section>.hooks.setup/teardown`; skip-versus-fail rules; ordering at dispose; the failed-setup abort path.

**Architectural constraints:** rows 3-column; no change to `BaseTest`'s constructors, `Execute`/`Verify`/`SaveApiResponse` signatures or protected abstract surface; no fixture change; hook runner disposed before the first test; same pipeline for hook steps and tests.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with requirement spec — no overrides. The spec's `teardown:` "list of steps" is a mapping of names to steps (a step needs a name for its row, `depends` and variables), recorded below.

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec; the user delegated decisions. | Run policy. | — |
| 2026-11-23 | [Level 2] The partial-delivery valve is not used: suite hooks ship with file-level teardown. | The hooks need no change to `BaseTest`'s protected surface (a subclass runs the steps through the existing protected `Execute`) and none to consumer fixtures (the bootstrapper owns creation and disposal). | Ship file-level only (the fallback). |
| 2026-11-23 | [Level 2] `teardown:` is a mapping of step name to step, not a YAML list. | A step needs a name: it is a row in the summary, a node for `depends` and a key in the variable store. The spec's "list of steps" is read as "an ordered sequence", which a mapping preserves. | A list with a `name:` key per step (more syntax, same result). |
| 2026-11-23 | [Level 2] The markers live inside the step token as `$teardown` and `$teardownFor`, deserialized into public `TestCase` properties. | The row shape is fixed at three columns and must reach `BaseTest.Execute` unchanged through the consumer's `[MemberData]`; the token is the only thing that travels. `$`-prefixed names cannot collide with DSL keys. | A fourth row column (breaks every consumer theory); a static registry keyed by test name (hidden global state). |
| 2026-11-23 | [Level 3] "Ran" means `Passed` or `Failed` in `TestDependencyStore`; a `Skipped` test does not count. | The spec: teardown does not run when every test of the file was skipped; a test that failed after creating data must still be cleaned up. | Count skipped (cleans up nothing, prints noise). |
| 2026-11-23 | [Level 3] A teardown step with an undefined variable is skipped; an ambiguous variable still fails. | Spec: an undefined variable means the creating test never extracted it, so there is nothing to clean up; ambiguity is an authoring error. | Fail on both (turns one failed test into two). |
| 2026-11-23 | [Level 3] Setup steps are unmarked, teardown-hook steps are marked. | A setup that cannot resolve a variable must fail the suite; a teardown must not add noise when its data was never created. | Mark both. |
| 2026-11-23 | [Level 3] Hooks run on a thread-pool thread and are awaited synchronously. | Fixture constructors run under xUnit's synchronization context; a continuation that resumes on it while the constructor blocks deadlocks. | `async` bootstrapper (changes every consumer fixture). |
| 2026-11-23 | [Level 3] A failed setup does not run the teardown hook. | The teardown would try to remove data a half-run setup may not have created and add failures to the one that matters. Authors who need cleanup after a partial setup put the cleanup in the same hook. | Always run teardown. |
| 2026-11-23 | [Level 4] Hook files are validated before any infrastructure starts. | A typo in a path must not leave a started service behind; there is nothing to dispose yet. | Validate when setup runs (needs the abort path for what could have been caught earlier). |
| 2026-11-23 | [Level 4] Hook paths resolve against the working directory (the test output folder), like `folders`. | The spec's rule; the csproj must copy the files (the integration example sets `ConfITTestFolders` to `TestCase;Hooks`). | Resolve against the config file's folder. |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Impl] Hooks run once per fixture instance; documented, not guarded. `Dispose` guards the teardown-hook runner so infrastructure always stops. The deadlock test uses an asynchronous stub (a synchronous one passed even without the thread-pool hop; proved red 20 s, green 63 ms). | A process-wide once-only guard needs a teardown moment xUnit does not provide. | Singleton plus process-exit hook |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- A file without `teardown:` and a config without `hooks:` behave exactly as before.
- A test file may not name a test `teardown`; the CHANGELOG records it.
- The hook runner never holds the mock server's port when a test starts.

## Key Files

- `src/ConfIT/Model/TestCase.cs`; `src/ConfIT/Reader/TestReader.cs`, `HookFile.cs`; `src/ConfIT/TestDependencyStore.cs`; `src/ConfIT/BaseTest.cs`
- `src/ConfIT/Config/HooksConfig.cs`, `ComponentConfig.cs`, `IntegrationConfig.cs`, `SuiteConfiguration.cs`
- `src/ConfIT/SuiteHookRunner.cs`, `SuiteHooks.cs`, `BootstrappedSuite.cs`, `SuiteBootstrapper.cs`
- `example/User.IntegrationTests/Hooks/`, `TestCase/16-teardown-and-hooks.yaml`; `example/User.ComponentTests/TestCase/13-teardown.yaml`
- `tools/check-testcases.py`; docs `doc/test-file-format.md`, `doc/suite-setup.md`, `doc/test-execution-flow.md`; `CHANGELOG.md`, `CLAUDE.md`
