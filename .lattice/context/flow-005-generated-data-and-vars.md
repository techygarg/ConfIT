---
feature: Generated Data and Test Variables
requirement_doc: .lattice/requirements/features/flow-005-generated-data-and-vars.md
created: 2026-11-23
status: complete
---

# FLOW-005 — Generated Data and Test Variables

> `{{$name}}` generators (`$uuid`, `$now`, `$timestamp`, `$randomInt`, `$randomString`, `$randomEmail`, `$runId`) and a test-level `vars:` block, so a suite can run twice against an environment that keeps its data. `make integration` proves it with a second pass over the `rerunnable`-tagged tests.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 10, with the injection design in §3.4 and the rerun proof in §3.5.

> **Process note.** This blueprint was written after the code. FLOW-005 was the pilot feature of the in-session run (the sub-agent run it replaced had been stopped for cost), and the per-feature blueprint-first rule came afterwards. The decisions below are the ones the code embodies, recorded with the reasoning that produced them. Every feature from FIX-003 on gets its blueprint first, and the checkpoint reply replaces this note.

## Design: Level 1 — Capabilities

- **Generate** — resolve `{{$name}}` and `{{$name(args)}}` to a fresh value each time the test runs.
- **Declare** — a test's `vars` are evaluated once, in order, before anything else in the test is injected.
- **Share** — a test's vars are recorded in the variable store so other tests read `{{Test.var}}`.
- **Fail early and clearly** — an unknown generator or a bad argument stops the test before the request is sent.
- **Prove a rerun** — a `rerunnable` example file and a second integration pass.

## Design: Level 2 — Components

| Component | Location | Responsibility |
|---|---|---|
| `ValueGenerators` | `Variable/ValueGenerators.cs` (internal static) | The generator vocabulary and its evaluation: `Generate(reference)` → `JToken`, `IsGenerator(reference)` |
| `InvalidGeneratorException` | `Variable/Exception/` | The one error for an unknown generator or a bad argument |
| `VariableInjector.Scope` | `Variable/VariableInjector.cs` (private) | What a `{{reference}}` resolves to during one test: generator → own vars → shared store |
| `VariableStore.SetLocal` | `Variable/VariableStore.cs` | Records a test var under its test name, in a table the short-name lookup never searches |
| `TestCase.Vars` | `Model/TestCase.cs` | The `vars` block as a `JObject?` (declaration order is the order of its properties) |
| Checker | `tools/check-testcases.py` | Reads generator names from `ValueGenerators.cs`; treats `vars` as sources with local precedence |

## Design: Level 3 — Interactions

```
BaseTest.RunTest
  └─ VariableInjector.Inject(testCase, VariableStore.Instance, testName)
       ├─ clone the test case (JSON round-trip, as before)
       ├─ DeclareVars: for each var, in order
       │     reject a name also in api.response.extract  → VariableCollisionException
       │     inject the value (it may use generators and earlier vars)
       │     Scope.Declare → local dictionary + store.SetLocal(testName, name, value)
       └─ inject api and mock interactions through the same Scope
            Scope.Resolve(reference)
              starts with '$'                → ValueGenerators.Generate
              "Owner.name", Owner = this test → own var, else store.Resolve(owner, name)
              "name"                          → own var, else store.Resolve(name)
```

An exact `{{ref}}` string value is replaced by the resolved token, so a number stays a number; a reference inside a longer string is stringified.

## Design: Level 4 — Contracts

```csharp
internal static class ValueGenerators
{
    public static bool   IsGenerator(string reference);   // true iff it starts with '$'
    public static JToken Generate(string reference);      // throws InvalidGeneratorException
}

public static class VariableInjector
{
    public static TestCase Inject(TestCase testCase, VariableStore store);                   // unchanged
    public static TestCase Inject(TestCase testCase, VariableStore store, string? testName); // new overload
}

public sealed class VariableStore
{
    public void SetLocal(string testName, string varName, JToken value);  // throws VariableCollisionException
    // Resolve(testName, varName) falls back to the local table; Resolve(varName) does not.
}

public sealed class TestCase { public JObject? Vars { get; set; } }
```

Generators (the `["name"] =` dictionary the checker reads):

| Generator | Arguments | Result |
|---|---|---|
| `$uuid` | none | string |
| `$now`, `$now(±N unit)` | optional offset: sign, integer, unit `s`/`m`/`h`/`d` | string, `yyyy-MM-dd'T'HH:mm:ss.fff'Z'` |
| `$timestamp` | none | integer (Unix seconds) |
| `$randomInt(a,b)` | two integers, `a ≤ b`, inclusive | integer |
| `$randomString(n)` | `n ≥ 1` | string of `[A-Za-z0-9]` |
| `$randomEmail` | none | `<32 hex>@example.com` |
| `$runId` | none | string; `CONFIT_RUN_ID` if set and not blank, else a process-static 12-hex fragment |

## Design Summary

**Compatibility.** `BaseTest`'s constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse` are untouched; the only edit in `BaseTest.cs` passes `testName` to the injector. `Inject(testCase, store)` stays and forwards with a null name. A suite that uses neither `vars` nor `$` references behaves exactly as before.

**Design status: Approved — built and verified.**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | Generators are a `["name"] =` dictionary in `ValueGenerators.cs`, and `tools/check-testcases.py` reads the names from it. | The roadmap's rule for new vocabularies: the checker follows `src/` instead of hardcoding names, so the two cannot drift. | A list in the checker (drifts); a public registry (the spec puts consumer-registered generators out of scope). |
| 2026-11-23 | A reference that starts with `$` is a generator and is recognised before the `Test.var` dot split. `IsGenerator` is a prefix test, so `$uuidd` is reported as an unknown generator rather than an undefined variable. | The spec's boundary condition, and the one rule that also holds for an argument containing a dot, which the `Test.var` split would otherwise misread as a test name. A `$name` could only ever have been an undefined variable before, so no working suite changes. | Match known names only (a typo would surface as "variable not defined", hiding the cause). |
| 2026-11-23 | `Scope` (private to `VariableInjector`) resolves generator → own var → store. | Local precedence is achieved without touching the store's lookup rules for anyone else, which the spec lists as the defer trigger. | Changing `VariableStore.Resolve(name)` to prefer a caller's test (a store semantics change for every test). |
| 2026-11-23 | Test vars live in a separate `VariableStore._vars` table and are reachable only as `{{Test.var}}`. | Spec decision: no short-name access. It means a var named `id` cannot turn another test's short `{{id}}` into an `AmbiguousVariableException`. | Store vars with extracted values (new ambiguity). |
| 2026-11-23 | A whole-value generator keeps its JSON type: `$randomInt` and `$timestamp` are numbers; `$now`, `$uuid`, `$randomString`, `$randomEmail` and `$runId` are strings. | Consistent with how `{{var}}` already preserves the type of an extracted number. | Everything a string (a `age: "{{$randomInt(18,65)}}"` body field would then be rejected by a typed API). |
| 2026-11-23 | `$now` returns a string, not a `JValue` date. | A date token is rewritten to local time and re-formatted by Newtonsoft on the way to the wire, which makes the sent text depend on the machine. The CHANGELOG and docs tell authors to assert response times with `isIsoDateTime`. | A `DateTime` token (non-deterministic wire text). |
| 2026-11-23 | A `vars` name that is also in `api.response.extract` throws `VariableCollisionException` before the request is sent. | Spec: "the same name defined twice … between `vars` and `extract`" uses the existing collision error. Failing at injection time gives the author the answer before any traffic. | Detect only when `extract` runs (the collision would surface after the request, and only when the test passes). |
| 2026-11-23 | `$runId` reads `CONFIT_RUN_ID` on every use and falls back to one process-static value when it is unset or blank. | A pipeline can set the id for the whole process, and the unit tests can change it without a reset hook. | Read once at type load (tests could not set it). |
| 2026-11-23 | Argument and range errors come out of the generators as `ArgumentException` / `OverflowException` and are wrapped once in `Generate` as `InvalidGeneratorException` naming the whole reference. | One wrapping site means every message names the generator, and `$now(+99999999d)` cannot escape as a raw overflow. | Each generator throwing the public type (the naming would be repeated eight times). |
| 2026-11-23 | `make integration` runs the first pass, then `TEST_TAGS=rerunnable … --no-build` against the same running services, then stops them. | `User.Api` wipes its database only at process start, so a second pass is a real rerun; `--no-build` avoids rebuilding between the passes. | A second `make` target (the verification gate would need to know about it). |
| 2026-11-23 | The example `Generators_ReachTheService` test sends every generator through the `Authorization` header and matches it with one `pattern`. | `GET /api/auth/verify` echoes that header, so the test sees each value as the service saw it, and the pattern fails if any generator stops producing its shape. | Asserting only that the test passes (a literal `{{$uuid}}` would pass too). |
| 2026-11-23 | A name repeated inside `vars` is not detected; only a `vars`/`extract` collision throws. Found in review. | The test file is parsed into a mapping before the injector sees it, and YamlDotNet and Newtonsoft both keep the last of a repeated key without an error (a probe test expecting `YamlException` failed on net9.0 and net10.0). Rejecting repeated keys means changing the reader for every key of every file, which is a library-wide behaviour change outside this feature. The docs, CLAUDE.md and the spec's design-override line say so instead of claiming the check. | Rejecting repeated keys in `YamlConverter` now (changes every suite that repeats a key by accident). Pinning the silent last-wins in a test (it would enshrine a quirk). |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

- [ ] Should the reader reject a repeated key anywhere in a test file (YAML and JSON)? Today the last one wins silently, so `vars: { a: 1, a: 2 }` and a duplicated test name both pass unnoticed. For the user to decide; it changes behaviour for existing suites.

## Constraints

- A `{{$name}}` that is not a generator is an error, and generator syntax is recognised before a `{{Test.var}}` lookup.
- Local precedence must not change `VariableStore`'s collision, ambiguity or short-name behaviour for other tests.
- `vars` evaluate once per test; FLOW-006 must reuse the evaluated values across attempts, not re-evaluate them.

## Key Files

- `src/ConfIT/Variable/ValueGenerators.cs`, `Variable/Exception/InvalidGeneratorException.cs`
- `src/ConfIT/Variable/VariableInjector.cs`, `Variable/VariableStore.cs`, `Model/TestCase.cs`, `BaseTest.cs`
- `test/ConfIT.UnitTest/Variable/ValueGeneratorsTests.cs`, `VariableInjectorTests.cs`, `VariableStoreTests.cs`, `Pipeline/GeneratedDataPipelineTests.cs`
- `example/User.ComponentTests/TestCase/08-generated-data.yaml`, `example/User.IntegrationTests/TestCase/11-generated-data.yaml`
- `Makefile` (`integration`), `tools/check-testcases.py`
- Docs: `doc/variable-extraction-and-injection.md`, `doc/test-file-format.md`, `skills/confit-integration-tests/references/state-and-data.md`

## Verification

Full gate on the final tree (`tmp/verification/20261123T162412Z-33236e`, "All 6 stage(s) passed"): unit 450 on net9.0 and 450 on net10.0 (baseline 374), component 33 (30), applauncher 7, integration 42 (39), then the `rerunnable` second pass, which reports 42 too because a test the filter skips returns early and counts as passed; only the three `rerunnable` tests make requests. Red proof: the new component cases fail on the pre-feature library with an undefined variable `email`. Rerun proof: the example database holds two generated users, ids 8 and 10, from the two passes with no wipe between them.

## Review

In-session `lattice:review` of the delta: 0 critical, 1 warning, 2 suggestions (entry in `.lattice/reviews/review-log.md`).

- **Warning (fixed by documenting):** the spec's "same name twice in `vars`" case is unenforceable at the injector — see the last Decisions Log row and the open question.
- **Suggestion:** `$randomString(n)` has no upper bound, so an author who writes `$randomString(2000000000)` allocates about 4 GB. Left as is: any cap is a DSL-contract number the author set deliberately; raise it with the user if it matters.
- **Suggestion:** the public two-argument `Inject(testCase, store)` evaluates `vars` but does not record them in the store, because it has no test name. `BaseTest` always uses the three-argument form; the two-argument one keeps its old callers working.
