---
feature: Subset Matching and Unordered Arrays
epic: Remove the Capability Ceiling
status: approved
priority: P1
depends_on: [FIX-003]
personas: [component-test-author, integration-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [ASSERT-007] Subset Matching and Unordered Arrays

## Problem Statement

Body matching is whole-body equality, with arrays compared by position. Every response field a test does not care about must be listed in `matcher.ignore`, and any field a service adds to a response breaks every test that does not list it. A collection the service returns in an unstable order (database order, parallel aggregation) cannot be asserted without ignoring the whole array. Test authors working against evolving real environments end up with long ignore lists that hide what the test is checking, or with brittle tests that fail on harmless changes.

## User / Personas

**integration-test-author** — a QA engineer testing deployed environments whose responses carry fields the test does not care about (ids, timestamps, audit fields) and whose shape grows as the service evolves. Wants to state only the fields that matter.

**component-test-author** — a developer asserting the fields of interest on a response while building an endpoint. Queries without an explicit sort return arrays in whatever order the store produces, and the developer does not want the test to depend on it.

## Scope

**In scope:**
- `matcher.mode: subset`: fields present in the actual response but absent from the expectation are ignored at every depth; every field in the expectation must be present in the actual response with an equal value; arrays must still have the same length
- `matcher.mode: strict` remains the default and behaves exactly as today
- `matcher.arrayOrder: any`: arrays are matched as multisets in both modes (order ignored, duplicates counted, nested arrays and objects handled); the default keeps positional comparison, and `ordered` names it explicitly
- Suite-wide defaults for both settings in `suite.config.yaml` at `<section>.matcher.mode` and `<section>.matcher.arrayOrder`; a test's own setting wins
- Both settings are validated when loaded: an unknown value is rejected with a message that lists the allowed values
- Failure output stays field-level under both settings, and array element moves are rendered readably
- Documentation and CHANGELOG entry for the new settings

**Out of scope:**
- A mode that applies to part of a body (path-scoped subset). Mode is per test or per suite.
- Array-contains and counting semantics ("the array has at least this element", "the array has 3 elements", "every element satisfies"). Those are ASSERT-008's `contains`, `count` and `each`.
- Changing how mock request bodies are matched. WireMock already matches them partially and without regard to order.
- JSON Schema validation (ASSERT-004) and numeric tolerance or fuzzy matching.
- Changing the library default from `strict`.

## Boundary Conditions

- `ignore`, `pattern` and `semantic` matchers keep applying in both modes, before the comparison, and their path syntax is unchanged.
- In subset mode an expected field missing from the actual response is a failure, including an expected `null`.
- In subset mode arrays must have the same length. Extra array elements are not ignored.
- Under `arrayOrder: any` each expected element is matched to a distinct actual element, so duplicates count: `[1, 1, 2]` does not match `[1, 2, 2]`.
- With `subset` and `any` together, an expected element is matched to an actual element under subset rules.
- Setting resolution order is the test's own `matcher` setting, then the suite default, then the built-in default (`strict`, positional).
- Matching must not modify the expected or actual bodies it is given.

## Assumptions

- FIX-003 is in place: matching no longer mutates its inputs, and failures go into one failure list.
- `<section>` in `<section>.matcher` means the `component` section or an integration environment block of `suite.config.yaml`, the sections that already hold `api`, `folders` and `filter`.
- Arrays in test responses are small (tens to a few hundred elements), so aligning elements pairwise is cheap enough. No performance target is set beyond the example suites running as fast as today.
- Authors turn subset on per test. No ConfIT suite relies on a global default of `subset`.

## Scenarios

### Scenario 1: Author asserts only the fields that matter

A test lists a few fields and ignores everything else the service returns, at every depth.

**Acceptance Criteria:**
- Given an expected body `{ name: Alice }`, an actual body `{ id: 7, name: Alice, address: { city: Paris } }` and `matcher.mode: subset`, when the response is verified, then the test passes
- Given an expected body `{ address: { city: Paris } }`, an actual body `{ address: { city: Paris, zip: "75001" } }` and `matcher.mode: subset`, when the response is verified, then the test passes
- Given the same expected and actual bodies as the first criterion and no `matcher.mode`, when the response is verified, then the test fails and the failure reports the extra fields, because `strict` is the default
- Given `matcher.mode: subset`, an expected body `{ name: Bob }` and an actual body `{ id: 7, name: Alice }`, when the response is verified, then the test fails and the failure names `name` with expected `Bob` and actual `Alice`
- Given `matcher.mode: subset` and an expected field `email` that the actual body lacks, when the response is verified, then the test fails and the failure names `email` as missing
- Given `matcher.mode: subset`, an expected `{ tags: [a, b] }` and an actual `{ tags: [a, b, c] }`, when the response is verified, then the test fails, because array lengths are kept

### Scenario 2: Author ignores array order

A test asserts the contents of a collection whose order the service does not guarantee.

**Acceptance Criteria:**
- Given `matcher.arrayOrder: any`, an expected `{ items: [{ id: 2 }, { id: 1 }] }` and an actual `{ items: [{ id: 1 }, { id: 2 }] }` in the default `strict` mode, when the response is verified, then the test passes
- Given `matcher.arrayOrder: any`, an expected `[1, 1, 2]` and an actual `[1, 2, 2]`, when the response is verified, then the test fails, because duplicates are counted
- Given `matcher.arrayOrder: any`, an expected `{ items: [{ tags: [b, a] }] }` and an actual `{ items: [{ tags: [a, b] }] }`, when the response is verified, then the test passes
- Given `matcher.arrayOrder: any` with `matcher.mode: subset`, an expected `[{ id: 2 }, { id: 1 }]` and an actual `[{ id: 1, n: a }, { id: 2, n: b }]`, when the response is verified, then the test passes
- Given no `arrayOrder` setting, an expected `[2, 1]` and an actual `[1, 2]`, when the response is verified, then the test fails, as it does today

### Scenario 3: Suite default applies unless the test overrides it

A team sets the dial once for a suite, and individual tests can still choose differently.

**Acceptance Criteria:**
- Given `suite.config.yaml` sets `matcher.mode: subset` in the active section, when a test with no `matcher.mode` runs, then it is compared in subset mode
- Given the same suite default and a test with `matcher.mode: strict`, when the test runs, then it is compared in strict mode
- Given a suite default of `matcher.arrayOrder: any` and a test with `matcher.arrayOrder: ordered`, when the test runs, then its arrays are compared by position
- Given a value outside the allowed set, such as `mode: loose`, in a test or in `suite.config.yaml`, when the file is loaded, then loading fails with a message that names the key and lists the allowed values
- Given no `matcher.mode` or `matcher.arrayOrder` anywhere, when any existing test runs, then its outcome is identical to the outcome before this feature

### Scenario 4: Mismatch still names the failing field

Relaxed matching must not turn failures into "the arrays differ". The author still sees which field of which element is wrong.

**Acceptance Criteria:**
- Given `matcher.arrayOrder: any`, an expected `[{ id: 1, n: a }, { id: 2, n: b }]` and an actual `[{ id: 2, n: b }, { id: 1, n: X }]`, when the response is verified, then the failure identifies the element with `id` 1 and the field `n`, with expected `a` and actual `X`
- Given `matcher.arrayOrder: any` and an expected element `{ id: 3 }` with no counterpart in the actual array `[{ id: 1 }, { id: 2 }]`, when the response is verified, then the failure names the array and shows the unmatched expected element
- Given the default positional comparison and an element that moved from index 0 to index 2, when the response is verified, then the failure names the array and states that an element moved, giving its original and its new position
- Given `matcher.mode: subset` and an expected `address.city` that differs from the actual value, when the response is verified, then the failure names `address.city` with expected and actual values

## Implementation Notes

1. Subset mode — extra actual fields ignored at every depth, array lengths kept, missing expected fields reported.
2. Order-insensitive arrays — multiset matching in both modes, including duplicates and nested structures.
3. Suite defaults with per-test override, and validation of the allowed values.
4. Failure rendering — field-level output after alignment, and readable array moves.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged.
- `ResultMatcher.MatchResponseBody(actual, expected, matcher, customMatchers)` and `MatchResult` keep their current public shape. The new settings reach matching through the existing `matcher` argument or through additional overloads; additions to `MatchResult` are init-only.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API (overloads only).
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency.
- `matcher.mode` and `matcher.arrayOrder`, and the suite-level defaults, are optional. A test file or config that does not use them behaves exactly as it does today. `SuiteConfig` keeps its existing members; the defaults are additive.
- The suite defaults are loaded and validated by the same path as other `suite.config.yaml` keys.
- No suite default in the example suites turns on subset mode, because that would weaken the existing example tests (56 at the time of the roadmap). Example tests set the mode per test.
- Example coverage: new numbered, block-style YAML cases in both `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/` covering subset on a user, `/api/examples/1` with the expected array reversed, and nested subset with any-order; each registered in its csproj. No JSON, no new example test class, no existing expectation edited.
- The negative path (subset still reports a wrong named field) is proven in the unit-test pipeline harness, not in the example suites, because the example suites must pass.
- `tools/check-testcases.py` reports 0 errors on all three example suites, accepts the new keys and rejects unknown values.
- Docs and skills are updated in the same change: `doc/matchers-and-patterns.md`, `doc/failure-output.md`, `doc/suite-setup.md`, the DSL section of CLAUDE.md, and any skills reference that lists "whole-body equality only" or "arrays compared by position" as a limitation.
- Defer rather than compromise if: failure output can't stay field-level under any-order matching.

## Open Questions

- [x] What is the explicit value for positional array comparison? Decision: `ordered`, which is also the behaviour when `arrayOrder` is omitted. Reason: a test must be able to override a suite default of `any` back to positional, and the roadmap names only `any`.
- [x] Which config sections hold the suite default? Decision: the `matcher` block of the `component` section and of each integration environment block. Reason: the roadmap writes the location as `<section>.matcher.{mode,arrayOrder}`, and those are the sections that already hold `api`, `folders` and `filter`.
- [x] Can a mode apply to part of a body? Decision: no, it applies per test or per suite only. Reason: the roadmap defines two levels; a path-scoped mode would be a separate DSL.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 6 (ASSERT-007)
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 3 (relaxed matching and richer assertions)
- Depends on (no spec file): FIX-003 Drop FluentAssertions 8; report every failure
- Builds on (shipped): [ASSERT-002 Field-Level Failure Output](assert-002-field-level-failure-output.md) — the output format that must survive relaxed matching
- Related: [ASSERT-008 Assertion Expressions and More Matchers](assert-008-assertion-expressions.md) — contains, count and each operators
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
