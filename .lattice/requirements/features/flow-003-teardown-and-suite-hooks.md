---
feature: Always-Run Teardown and Suite Hooks
epic: Expand the Use Case Surface
status: approved
priority: P1
depends_on: [FIX-002, FLOW-005]
personas: [integration-test-author, ci-engineer]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [FLOW-003] Always-Run Teardown and Suite Hooks

## Problem Statement

A test that creates data in a persistent environment has no guaranteed cleanup. Today the workaround is a trailing DELETE test in the same file. It is skipped when a prerequisite fails (`depends:`) or when a tag or name filter hides it, so a failing run leaves orphaned records that break the next run, and it needed a DELETE that returns a body, because a 204 could not be asserted (FIX-002 removed that limit). Suite-wide fixtures have the same gap: creating a record that every test needs, and removing it afterwards, takes C# code in the consumer's fixture, which the declarative workflow is meant to avoid.

## User / Personas

**integration-test-author** — a QA engineer who reruns the same suite against a shared environment and wants the data a run creates removed whether the tests passed or failed, without writing C#.

**ci-engineer** — owns the pipeline that runs the suite on every deployment. Needs suite-level setup (a known record) and teardown (removing it) declared next to the tests, and needs a failed setup to stop the run cleanly instead of leaving a started service behind.

## Scope

**In scope:**
- A file-level `teardown:` list of steps, written in the same DSL as tests, run after the file's tests whenever at least one of those tests ran, bypassing tag and name filters
- A teardown step is skipped, with a reason, when a variable it uses is undefined or when its own `depends` did not pass; a step that fails is reported as its own row, does not change the results of earlier tests and does not stop later steps
- `teardown` becomes a reserved top-level key, so a test cannot be named `teardown`
- Suite hooks in `suite.config.yaml`: `hooks.setup` and `hooks.teardown`, each naming a DSL file of steps. Config loading expands `${...}` eagerly and skips lists, so hooks reference files rather than holding inline steps
- Setup hook steps run before the suite's first test. Teardown hook steps run when the suite is disposed, before the summary prints and while the service under test is still running
- Values that hook steps extract go into the same variable store as any other test, so a teardown hook can delete what a setup hook created
- A failed setup hook fails the suite start and disposes the infrastructure the bootstrap had already started
- Test rows stay 3-column `(testName, JToken, sourceFile)`, so consumers' `[MemberData]` test classes need no change

**Out of scope:**
- File-level `setup:`. A test at the top of the file is already the setup, and `depends:` expresses its failure.
- Inline hook steps inside `suite.config.yaml`.
- Teardown that runs after each test, or is attached to a single test.
- A public, reusable step-runner API for consumers (the roadmap's partial-delivery question, "make a public step runner?").
- Non-HTTP cleanup such as database scripts or queue purges.
- Parallel execution (Gap 15).

## Boundary Conditions

- File teardown runs only when at least one test of the file executed, whether it passed or failed. When every test of the file was skipped, teardown does not run.
- Teardown steps run in definition order after the file's last test and appear in the suite summary as their own rows.
- A step may use variables extracted by the file's tests, and `vars` stored by them (FLOW-005), including from tests that failed.
- A step that uses an undefined variable is skipped, not failed: the test that should have created the data never extracted it, so there is nothing to clean up.
- A step's `depends` may name tests of the same file or earlier steps of the same `teardown` list.
- Suite hooks apply to suites created through `SuiteBootstrapper` from `suite.config.yaml`. A suite wired manually, without the bootstrapper, gets file-level teardown only.
- A hook file is not discovered as an ordinary test file. Its path is relative to the test project's output folder, like the `folders` entries, and it lives outside the folder `TestReader` scans.
- The hook runner must not leave the mock server bound to its port when the first test starts.
- Within one run, hooks execute once per suite fixture: setup at creation, teardown at disposal.

## Assumptions

- FIX-002 is in place, so a 204 DELETE can be asserted, and FLOW-005 is in place, so `vars` survive a failed test.
- Tests within a file run in definition order, so rows appended after the last test run after it (FLOW-001's execution model).
- The service under test is still reachable while the teardown hook runs; infrastructure is disposed after it.
- Consumers' fixtures already pass the rows they receive to `Execute` and dispose the bootstrapped suite, so no fixture change is needed to gain either capability.

## Scenarios

### Scenario 1: Teardown runs after the file's tests

A file creates data and cleans it up in `teardown:`, and the cleanup runs under any filter that ran part of the file.

**Acceptance Criteria:**
- Given a file with tests `CreateUser` and `GetUser` and a `teardown:` step `DeleteUser` that deletes the created user and expects 204, when the file runs, then `DeleteUser` executes after `GetUser` and appears in the suite summary as its own row
- Given teardown steps that delete the user (expecting 204) and then request it again (expecting 404), when the file runs, then both steps pass, showing that the deletion took effect
- Given a tag or name filter that selects at least one test of the file, when the file runs, then the teardown steps run although they match neither the selected tags nor the selected names
- Given a filter that selects none of the file's tests, when the file runs, then the teardown steps do not run

### Scenario 2: Teardown copes with failed and missing data

A teardown must not turn a failed test into noise, and must not leave work undone because of an unrelated failure.

**Acceptance Criteria:**
- Given a test that fails after its `vars` were stored, when the file's teardown runs, then a step that uses `{{CreateUser.email}}` runs with the stored value
- Given a teardown step that uses `{{userId}}` and `CreateUser` failed before extracting it, when the teardown runs, then the step is skipped with a reason that names the undefined variable and is not reported as failed
- Given a teardown step whose own `depends` names a test or an earlier step that did not pass, when the teardown runs, then the step is skipped with a reason that names it
- Given a teardown step whose response differs from its expectation, such as a DELETE that returns 500 instead of 204, when the teardown runs, then the step is reported as failed in its own row, the file's test results are unchanged, and the later steps still run
- Given a file that defines a test named `teardown`, when the file is loaded, then loading fails with a message that names the file and says the key is reserved

### Scenario 3: Suite hooks create and remove suite-wide data

A pipeline declares a record every test needs and removes it when the suite ends, with no C# fixture code.

**Acceptance Criteria:**
- Given `hooks.setup` names a DSL file in `suite.config.yaml`, when the suite is bootstrapped, then the file's steps run in order before the suite's first test
- Given `hooks.teardown` names a DSL file, when the suite is disposed, then its steps run before the suite summary prints and before the service under test is stopped, and their results appear in the summary
- Given the setup hook creates a suite user and extracts its id, when the teardown hook deletes the user by that id, then the delete passes and the user no longer exists after the suite finishes
- Given a test that reads the suite user, when it runs after the setup hook, then it passes
- Given a hook file named in `hooks.setup`, when the suite's test cases are read, then the hook's steps are not executed again as ordinary tests
- Given a component suite with a mock server port and a setup hook, when the first test starts, then its mock server starts on the configured port without a bind error

### Scenario 4: Failed setup stops the suite cleanly

A broken setup must not leave a running service or an unusable half-started suite behind.

**Acceptance Criteria:**
- Given a setup hook step whose response differs from its expectation, when the suite is bootstrapped, then bootstrapping fails with that step's failure message and no test sends a request
- Given the same failure in a command-mode suite, when bootstrapping fails, then the application process the bootstrap launched has been stopped
- Given the same failure in an in-process suite, when bootstrapping fails, then the in-process host has been disposed
- Given `hooks.setup` names a file that does not exist or that contains an invalid step, when the suite is bootstrapped, then bootstrapping fails with a message that names the config key and the file
- Given a teardown hook step that fails, when the suite is disposed, then the failure is reported in the summary and the service under test is still stopped

### Scenario 5: Existing suites and fixtures are unaffected

Neither capability changes what a suite that does not use it sees.

**Acceptance Criteria:**
- Given a test file without `teardown:`, when `TestReader` reads it, then it returns the same rows as before this feature
- Given a file with `teardown:`, when `TestReader` reads it, then the teardown steps come back as ordinary 3-column rows, and an existing `[MemberData]` test class runs them without any source change
- Given a `suite.config.yaml` without `hooks:`, when the suite is bootstrapped and disposed, then it behaves as before
- Given a suite wired without `SuiteBootstrapper`, when its tests run, then file-level teardown works and hooks are not run

## Implementation Notes

1. File-level teardown — steps that run after the file's tests, bypass filters, and skip or fail on their own rows.
2. Reserved key and row compatibility — `teardown` reserved, rows unchanged in shape.
3. Suite hooks — setup before the first test, teardown at disposal, running DSL files with shared variables.
4. Failed-setup cleanup — infrastructure disposed when a hook fails, and the mock port left free.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`, and its protected surface gains no new abstract members. Consumers' existing fixtures and subclasses compile and behave unchanged.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape, including the rows a `teardown:` block adds. `TestHttpClient`, `ResultMatcher.MatchResponseBody` and `MatchResult` keep their public API.
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency.
- `teardown`, `hooks.setup` and `hooks.teardown` are optional. A file or config that does not use them behaves exactly as it does today. Making `teardown` a reserved top-level key is a compatibility change recorded in the CHANGELOG: a test already named `teardown` must be renamed.
- Hooks name files because config loading expands `${...}` eagerly and skips lists. The path of a hook file is resolved like the `folders` entries.
- The hook runner executes steps through the same pipeline as tests. It is disposed before the first test starts, so the mock server's port is free.
- Bootstrap failure paths dispose whatever the bootstrap started, in every startup mode (in-process, command, integration).
- Example coverage: new numbered, block-style YAML in both `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/`: a new file whose teardown deletes a user (204) followed by a request for it (404), and integration hooks that create and delete a suite user that one test reads; each registered in its csproj. `01-user-lifecycle.yaml` never gains a teardown, because files 03, 04 and the JSON reference read its `test@test.com` user. The example service gains `DELETE /api/user/{id}` returning 204 or 404, an additive change. No JSON, no new example test class, no existing expectation edited.
- The second `make integration` pass added with FLOW-005 (`TEST_TAGS=rerunnable`) must pass with the new teardown in place, which proves the cleanup.
- Negative paths (skipped steps, failing steps, failed setup and disposal) are proven in unit tests and the pipeline harness, not in the example suites, because the example suites must pass.
- `tools/check-testcases.py` accepts the reserved `teardown` key and hook files, which it does not today (it requires `api` on every top-level key), and reports 0 errors on all three example suites.
- Docs are updated in the same change: `doc/test-file-format.md`, `doc/suite-setup.md`, `doc/test-execution-flow.md`, the DSL section and "Core Components" of CLAUDE.md, and `.lattice/insights/architecture.md` "Current Architecture" if the execution order changes; plus the skills references that call the lack of teardown a limitation.
- Defer rather than compromise if: suite hooks need changes to BaseTest's protected surface or to consumer fixtures. Under the roadmap's approved partial-delivery policy the suite-hook half is then dropped, file-level teardown ships alone, and the result is reported as compromised with the question "make a public step runner?".

## Open Questions

- [x] Are hooks run when a suite is wired manually, without `SuiteBootstrapper`? Decision: no; hooks run only through the bootstrapper, and the docs say so. Reason: running them requires owning the suite's lifecycle, which only the bootstrapper does, and the roadmap forbids changing consumer fixtures.
- [x] Does a failing teardown step stop the remaining steps? Decision: no; later steps still run unless their own `depends` fails. Reason: a cleanup that stops at the first failure leaves more data behind.
- [x] What may a teardown step's `depends` name? Decision: tests of the same file, or earlier steps of the same `teardown` list. Reason: `depends:` already means "earlier entries of the same file", and a step that depends on the test that created its data is the common case.
- [x] Where do hook files live? Decision: outside the folder that `TestReader` scans, with the path given relative to the output folder. Reason: a hook file in the scanned folder would also run as ordinary tests.
- [x] Does this spec narrow the epic table's summary, "Declarative Setup / Teardown: suite-level HTTP setup and teardown calls in config"? Decision: yes. Suite-level setup and teardown arrive as hooks that name DSL files, and a file-level `teardown:` is added, while a file-level `setup:` is dropped. Reason: the roadmap scopes FLOW-003 this way, and a first test in a file is already its setup.

## Links

- Design: [flow-003-teardown-and-suite-hooks.md](../../context/flow-003-teardown-and-suite-hooks.md)
- Design override: one — the spec's `teardown:` "list of steps" is a mapping of step name to step (a step needs a name for its summary row, `depends` and variables); the order of the mapping is the order of the steps
- Design alignment: L4 consistent with the requirement spec apart from the override above.
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 11 (FLOW-003); row design in section 3.4
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 4 (always-run setup and teardown)
- Depends on: [FLOW-005 Generated Data and Test Variables](flow-005-generated-data-and-vars.md) (cross-epic: Remove the Capability Ceiling); FIX-002 Empty and bodyless responses (no spec file)
- Builds on (shipped): [FLOW-002 Test Dependency Graph](flow-002-test-dependency-graph.md) — the `depends:` rules teardown steps follow; [ENV-004 Declarative Suite Configuration](env-004-declarative-suite-bootstrap.md) — the bootstrapper and `suite.config.yaml` that carry `hooks`; [ENV-005 AppLauncher](env-005-app-launcher.md) — the command-mode infrastructure a failed setup must stop
- Epic index: [expand-the-use-case-surface.md](../epics/expand-the-use-case-surface.md)
