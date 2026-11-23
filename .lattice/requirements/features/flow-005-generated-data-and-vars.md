---
feature: Generated Data and Test Variables
epic: Remove the Capability Ceiling
status: complete
priority: P1
depends_on: []
personas: [integration-test-author, component-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [FLOW-005] Generated Data and Test Variables

## Problem Statement

Integration suites run again and again against real, persistent environments. A test that creates a user with a fixed email passes the first time and fails the second time with a conflict. The repository's own skills documentation calls "passes the first time, fails the second" the characteristic integration-suite bug. A test file cannot generate unique values (ids, timestamps, random strings, emails), so the only workaround is a `${RUN_ID}` environment variable that the caller must set before every run and that is identical for every use within a run. There is also no way to declare a value once per test, such as a generated email, and reuse it in the request, the expected response and later steps.

## User / Personas

**integration-test-author** — a QA engineer who reruns the same suite against a shared QA or staging environment and cannot wipe its data between runs. Needs every run to create records that do not collide with the last run's.

**component-test-author** — a developer who needs the same generated value in the API request and in the mock interactions of one test, so the mock matches what the service sends.

## Scope

**In scope:**
- Generators written `{{$name}}`, usable wherever `{{variable}}` injection works today (request path, params, headers and body, expected response body, mock request and response bodies):
  - `{{$uuid}}` — a new UUID
  - `{{$now}}` — the current UTC time in ISO 8601, and `{{$now(+1d)}}` — the current time plus an offset
  - `{{$timestamp}}` — the current Unix time in seconds
  - `{{$randomInt(a,b)}}` — a random integer from `a` to `b`, inclusive
  - `{{$randomString(n)}}` — `n` random letters and digits
  - `{{$randomEmail}}` — a unique address at `example.com`
  - `{{$runId}}` — an identifier that is stable for the process and can be set with `CONFIT_RUN_ID`
- A value that is exactly one generator keeps its JSON type; a generator inside a longer string produces text
- Every occurrence of a generator is evaluated afresh, except `{{$runId}}`
- A test-level `vars:` block of named values, evaluated once per test in declaration order, stored even when the test fails, with a test's own vars taking local precedence over same-named variables from other tests; other tests reach them as `{{Test.var}}`
- Unknown generators and bad generator arguments fail with an error that names the problem
- A rerun proof in the examples: a `rerunnable`-tagged example file, and a second `make integration` pass against the same running services

**Out of scope:**
- Seeded or reproducible random sequences. Only `$runId` can be fixed, through `CONFIT_RUN_ID`.
- Realistic fake data (names, addresses, phone numbers) and a way for consumers to register their own generators.
- Running one test with many input rows (FLOW-004).
- Cleaning up the data a test creates (FLOW-003).
- Arithmetic or string functions on variables, which FLOW-001 excluded from the DSL.
- Persisting generated values between processes or runs.

## Boundary Conditions

- Generators are evaluated when the test executes, once per occurrence, not when the file is loaded.
- `{{$randomInt(a,b)}}` and `{{$timestamp}}` produce numbers when they are the whole value; every other generator produces a string; any generator inside a longer string produces text.
- `{{$now}}` is UTC. An offset is a sign, an integer and a unit of `s`, `m`, `h` or `d`.
- `{{$randomEmail}}` uses the reserved domain `example.com`, so no real mailbox is addressed, and its output satisfies the `isEmail` matcher.
- `{{$runId}}` is the same for every use in one process and differs between processes unless `CONFIT_RUN_ID` is set.
- A name starting with `$` is reserved for generators. Generator syntax is recognised before a `{{Test.var}}` lookup.
- `vars` values are fixed for the life of the test: a value is evaluated once and reused wherever the test refers to it, including when the test is executed more than once (FLOW-006).
- The same name defined twice in one test, in `vars` or between `vars` and `extract`, is rejected with the existing variable-collision error.
- `${ENV_VAR}` interpolation is unchanged.

## Assumptions

- Test names are unique within a suite run, because the variable store is keyed by test name.
- FLOW-001's `extract`, `{{variable}}` and `{{Test.var}}` behaviour is shipped and stays as it is. It is a shipped baseline rather than a roadmap dependency.
- The environments under test accept addresses at `example.com`.
- The rerun proof relies on the example service keeping its data between two passes of the integration suite; it wipes its database only when its process starts.

## Scenarios

### Scenario 1: Author generates fresh values in a test

A test creates a record with values that are unique on every run.

**Acceptance Criteria:**
- Given a request body field with the value `{{$uuid}}` used twice in one request, when the test runs, then both values sent are valid UUIDs and they differ from each other
- Given `{{$now}}` and `{{$now(+1d)}}` in one test, when the test runs, then the first is an ISO 8601 UTC time within 5 seconds of the run time and the second is 24 hours after the first, within 5 seconds
- Given `{{$timestamp}}` as a whole value, when the test runs, then the value sent is a JSON number equal to the current Unix time in seconds, within 5 seconds
- Given `{{$randomInt(1,5)}}` as a whole value and `n-{{$randomInt(1,5)}}` as another value, when the test runs, then the first is sent as a JSON number from 1 to 5 and the second is sent as a string
- Given `{{$randomString(8)}}`, when the test runs, then the value sent is 8 characters, each a letter or a digit
- Given `{{$randomEmail}}`, when the test runs, then the value sent ends in `@example.com` and satisfies the `isEmail` matcher

### Scenario 2: Run id is stable within a run

A test file can tag everything created in one run with one identifier, and a pipeline can supply its own.

**Acceptance Criteria:**
- Given `{{$runId}}` in two different tests of one run, when both run, then both resolve to the same value
- Given `{{$runId}}` used twice in one test, when the test runs, then both occurrences are identical
- Given `CONFIT_RUN_ID` is set to `ci-123`, when a test uses `{{$runId}}`, then it resolves to `ci-123`
- Given two separate runs that do not set `CONFIT_RUN_ID`, when each resolves `{{$runId}}`, then the two values differ

### Scenario 3: Author declares per-test variables

A value is declared once and reused in the request, the expectation and later tests.

**Acceptance Criteria:**
- Given `vars: { email: "{{$randomEmail}}" }` and a request body and an expected response body that both use `{{email}}`, when the test runs, then both contain the same generated address
- Given `vars` declared in the order `a: "{{$uuid}}"` then `b: "id-{{a}}"`, when the test runs, then `b` is `id-` followed by the value of `a`
- Given a later test that refers to `{{CreateUser.email}}`, when it runs, then it resolves to the value `CreateUser` used
- Given a test with a var named `id` and another test that extracted a variable named `id`, when the first test refers to `{{id}}`, then it resolves to its own var
- Given a test that fails after its vars were evaluated, when a later test that does not depend on it refers to `{{CreateUser.email}}`, then the value is still available
- Given the same name defined twice in one test, whether twice in `vars` or once in `vars` and once in `extract`, when the test runs, then it fails with the existing variable-collision error

### Scenario 4: Bad generator definitions fail with a clear message

A misspelt generator or impossible argument is reported at once and never silently sent as literal text.

**Acceptance Criteria:**
- Given the value `{{$uuidd}}`, when the test runs, then it fails with an error that names `$uuidd` and lists the supported generators, and the request is not sent
- Given `{{$randomInt(5,1)}}`, when the test runs, then it fails with an error that names the generator and states that the minimum exceeds the maximum
- Given `{{$randomString(0)}}`, when the test runs, then it fails with an error that names the generator and the bad length
- Given `{{$randomInt(a,b)}}`, when the test runs, then it fails with an error that names the generator and says the arguments must be integers
- Given `vars: { x: "{{nope}}" }` where no variable `nope` exists, when the test runs, then it fails with the existing undefined-variable error naming `nope` and the test

### Scenario 5: Reruns pass against the same environment

The same suite can be run twice against services that keep their data, with no cleanup in between.

**Acceptance Criteria:**
- Given a file tagged `rerunnable` that creates a user with a generated email and asserts on it, when the integration suite runs twice in a row against the same running services without a database wipe, then both runs pass
- Given `make integration` completes, when its log is read, then the full suite ran once and the `rerunnable` tests ran a second time against the same running services
- Given a component test that uses one generated email both in the API request and in a mock interaction, when it runs, then the mock matches the request and the test passes

## Implementation Notes

1. Generators — the eight generators with their type rules, per-occurrence freshness and the run id.
2. Test variables — `vars` evaluated once in order, stored even when the test fails, with local precedence.
3. Clear errors for unknown generators and bad arguments.
4. Rerun proof — a `rerunnable` example file and the second integration pass.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` and `ResultMatcher.MatchResponseBody` / `MatchResult` keep their public API.
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency; randomness comes from the framework.
- `vars` is a new optional test-level key and `{{$name}}` is a new reserved syntax. A test file that does not use them behaves exactly as it does today. A `{{$name}}` that is not a generator is an error; before this feature such a name could only have been an undefined variable, so no working suite is affected.
- Existing `{{variable}}`, `{{Test.var}}` and `${ENV_VAR}` semantics, and the variable store's collision and ambiguity rules, are unchanged. Local precedence for a test's own vars must be achieved without changing the store's semantics for other tests.
- The generator vocabulary is declared as a `["name"] =` dictionary in `src/ConfIT/`, so `tools/check-testcases.py` reads it instead of hardcoding names. The checker must stop reporting `vars` entries as never extracted, understand `{{$generator}}` and `{{Test.var}}`, apply local precedence, and report 0 errors on all three example suites.
- Example coverage: new numbered, block-style YAML cases in both `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/`, including a `rerunnable`-tagged file whose generated email also feeds the component mocks; each registered in its csproj. No JSON, no new example test class, no existing expectation edited.
- `make integration` gains a second pass with `TEST_TAGS=rerunnable` against the same running services, because `example/User.Api` wipes its database only at process start. Both passes belong to the verification gate's `integration` stage.
- Docs and skills are updated in the same change: `doc/variable-extraction-and-injection.md`, `doc/test-file-format.md`, the DSL section of CLAUDE.md, and the skills references that present "no generated data" or the `${RUN_ID}` workaround as the only answer.
- Defer rather than compromise if: local precedence would need `VariableStore` semantics changes.

## Open Questions

- [x] In what unit is `{{$timestamp}}`? Decision: Unix time in seconds. Reason: the roadmap names the generator without a unit, and seconds is the common convention in request-testing tools.
- [x] What offset syntax does `{{$now(...)}}` take? Decision: a sign, an integer and a unit of `s`, `m`, `h` or `d`; the roadmap shows `+1d`. Reason: the smallest set that covers seconds to days with one rule.
- [x] Which characters does `{{$randomString(n)}}` use? Decision: upper- and lower-case letters and digits. Reason: safe in paths, headers and JSON without escaping.
- [x] Can other tests reach a test's `vars` by short name? Decision: no, only as `{{Test.var}}`. Reason: the roadmap says other tests reach them that way, and it avoids new ambiguity with `extract` values.

## Links

- Design: [flow-005-generated-data-and-vars.md](../../context/flow-005-generated-data-and-vars.md)
- Design override: one — the spec's "same name defined twice … in `vars`" collision case is not enforced. A test file is parsed into a mapping first, and both YAML (YamlDotNet) and JSON (Newtonsoft) keep the last of a repeated key without an error, so the injector never sees two entries. The `vars`/`extract` collision is enforced. Closing the gap means rejecting repeated keys in the reader for every key of every file, a library-wide behaviour change recorded as a question for the user.
- Design alignment: L4 contracts confirmed consistent with this spec (blueprint written after the build; see its process note)
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 10 (FLOW-005); injection design in section 3.4; rerun proof in section 3.5
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 5 (generated data)
- Builds on (shipped): [FLOW-001 Variable Extraction + Injection](extraction-and-injection.md) — the variable store and `{{variable}}` syntax this feature extends
- Related: [FLOW-003 Always-Run Teardown and Suite Hooks](flow-003-teardown-and-suite-hooks.md) — teardown steps use `vars` stored by failed tests; [FLOW-006 Retry, Poll-Until, Delay and Timeout](flow-006-retry-poll-delay-timeout.md) — `vars` are evaluated once across attempts
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
