---
feature: Verification Failure Contract
requirement_doc: .lattice/requirements/features/fix-003-verification-failure-contract.md
created: 2026-11-23
status: complete
---

# FIX-003 — Verification Failure Contract

> Drop the FluentAssertions 8 reference from the library, and make one failed verification report everything that is wrong in one `ConfITAssertionException`. It is the single verification path that ASSERT-006, ASSERT-007, ASSERT-010, FLOW-006 and MOCK-001 plug into.

Plan: `.lattice/insights/must-have-roadmap.md` §3.1 and §4 item 3 (foundation flow, §3.7). Architecture rules: `.lattice/insights/architecture.md` "Recommended Direction" (`Matching` depends on `Model` and `Reporting` only; `BaseTest.RunTest` is a coordinator, not the implementation).

## Design: Level 1 -- Capabilities

Taken from [fix-003-verification-failure-contract.md](../requirements/features/fix-003-verification-failure-contract.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `ConfITAssertionException` | new, public | `src/ConfIT/ConfITAssertionException.cs` | The one failure type: carries the list of failure texts and renders them as the message | replaces the `AssertionFailedException` FluentAssertions threw from `BaseTest.Verify`; sits next to `BaseTest` in the root orchestration types |
| `ResponseVerifier` | new, internal | `src/ConfIT/Matching/ResponseVerifier.cs` | Runs the checks of one verification in order (status code, then the body) and returns every failure; the seam later features append to | the body of today's `BaseTest.Verify` (lines 172-183) |
| `MatchResult` | modified, public | `src/ConfIT/Matching/MatchResult.cs` | Gains `Failures`: the failure texts behind `Description` | existing record; `Passed` and `Description` keep their meaning |
| `ResultMatcher` | modified, public static | `src/ConfIT/Matching/ResultMatcher.cs` | Works on copies of both bodies; collects semantic failures, pattern failures and the diff instead of stopping at the first | existing four-step pipeline (`BodyPresence`, semantic, pattern/ignore, diff) |
| `SemanticMatcher` | modified, public static | `src/ConfIT/Matching/SemanticMatcher.cs` | New internal `Evaluate` returns every failure and removes each evaluated field from both tokens; public `Apply` keeps its contract by delegating | existing `Apply` (still tested by `SemanticMatcherTests`) |
| JSON diff options | modified | `ResultMatcher` | `JsonDiffPatch` in `TextDiffMode.Simple`, so long strings diff as whole values | the `new JsonDiffPatch()` call |
| `BaseTest.Verify` | modified | `src/ConfIT/BaseTest.cs` | Same signature; asks `ResponseVerifier` for failures and throws one `ConfITAssertionException` | existing `protected virtual Verify` |
| `tools/check-package.sh` | new | `tools/` | Packs nothing itself: reads a `.nupkg` and fails when its dependency list names a forbidden package | shared executables live in `tools/` (CLAUDE.md) |
| `make pack.check` + gate stage | new | `Makefile`, `.lattice/verification.yaml` | Packs the library into `tmp/pack`, runs `check-package.sh`; the gate runs it as stage `pack` | moved here from TOOL-008 (see Decisions Log) |
| Package references | modified | `ConfIT.csproj`, `ConfIT.UnitTest.csproj` | `FluentAssertions` leaves the library; `FluentAssertions 7.2.0` becomes a direct reference of the unit tests | unit tests get 8.10.0 only transitively today |

Challenged and rejected as components:
- A public `VerificationFailure` type, and the internal one the roadmap names. Nothing in this feature needs to tell failures apart by kind; the texts are what is reported and what later features append to. An internal record can be added when a feature needs a kind, without breaking anything.
- A separate formatter class for the report. The layout is five lines of string building and has one caller (the exception).

```mermaid
graph TD
    BaseTest -->|Verify| ResponseVerifier
    BaseTest -->|throws| ConfITAssertionException
    ResponseVerifier --> ResultMatcher
    ResultMatcher --> BodyPresence
    ResultMatcher --> SemanticMatcher
    ResultMatcher --> DeltaFormatter
    ResultMatcher --> MatchResult
    ResponseVerifier --> Model
    ResultMatcher --> Model
    BodyPresence --> Reporting
    DeltaFormatter --> Reporting
```

Dependency direction follows the target: `Matching` depends on `Model` and `Reporting` and nothing in `Matching` depends on `BaseTest`. `ConfITAssertionException` has no dependencies. The domain-driven-design atom does not apply: the library has no domain layer, aggregates or repositories.

## Design: Level 3 -- Interactions

```mermaid
sequenceDiagram
    participant R as BaseTest.RunTest
    participant V as BaseTest.Verify
    participant RV as ResponseVerifier
    participant RM as ResultMatcher
    R->>V: response, actualBody, expectedBody, api
    V->>RV: actual status, expected status, bodies, matcher, custom matchers
    RV->>RV: status differs? add one failure (never stops here)
    RV->>RM: MatchResponseBody(actual, expected, matcher, custom)
    RM->>RM: BodyPresence.Check on the originals (before any clone)
    alt body empty / not JSON / expected-empty violated
        RM-->>RV: failed MatchResult, one failure
    else
        RM->>RM: clone actual and expected
        RM->>RM: semantic: evaluate every spec, remove each evaluated field from both clones
        RM->>RM: pattern: check every addressed field, remove it from actual
        RM->>RM: ignore: remove from both
        RM->>RM: diff (Simple text mode); a delta is one failure
        RM-->>RV: MatchResult with every failure in order
    end
    RV-->>V: failures (empty when everything passed)
    V-->>R: returns, or throws ConfITAssertionException(failures)
```

Rules the flow encodes:
1. **Order of failures**: status code; then, for a body that is not a plain JSON comparison, the one body-presence failure; otherwise semantic failures in definition order, pattern failures in definition order, then the diff.
2. **Nothing short-circuits** except `BodyPresence`, which has nothing structural to compare after it: an empty or non-JSON body has no fields for the other steps.
3. **Excluded from the diff**: every field a semantic matcher evaluated (pass or fail), every field a pattern addressed and every `ignore` field, so a wrong field is reported once.
4. **Pattern**: for every property whose name and parent match the addressed path, a value that does not match the regex is a failure, and the property is removed from the actual copy. A pattern that addresses nothing is not a failure (wildcard paths over empty arrays rely on it).
5. **Absent semantic field**: a failure (`Semantic matcher '…': field '…' was absent from the response`, the existing text), not an exception. The public `SemanticMatcher.Apply` keeps throwing for it, by delegating and rethrowing, so its callers and tests are untouched.
6. **Inputs untouched**: `MatchResponseBody` clones both bodies once, up front, and every mutation lands on the clones.
7. **One failure is the message on its own; several get a count header** and numbered entries, separated by a blank line.
8. **Definition errors are not failures**: an unknown matcher name or malformed spec still throws from `SemanticMatcher.ValidateSpecs` before the request; an invalid regex still throws `ArgumentException` out of verification.

Characterization comes first (Implementation Notes slice 1): pipeline-harness tests pin which responses pass and fail today and the messages that survive, before any `src/` change.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT;

/// <summary>A verification of one test's response failed. Every failure found in that run is listed.</summary>
public sealed class ConfITAssertionException : Exception
{
    /// <exception cref="ArgumentException">failures is empty</exception>
    public ConfITAssertionException(IReadOnlyList<string> failures);

    public IReadOnlyList<string> Failures { get; }
    // Message: Failures[0] when there is one failure; otherwise
    //   "{n} verification failures:" + "\n\n" + "1. {first}" + "\n\n" + "2. {second}" ...
}
```

```csharp
namespace ConfIT.Matching;

public sealed record MatchResult(bool Passed, string? Description)      // existing positional shape
{
    public static MatchResult Ok { get; }                                // existing
    public IReadOnlyList<string> Failures { get; init; }                 // new: when not set, [Description] for a failed
                                                                         //      result and empty for a passed one
    internal static MatchResult Failed(IReadOnlyList<string> failures);  // Description = failures joined by a blank line
}

internal static class ResponseVerifier
{
    /// <returns>Every failure, in report order; empty when the response satisfies the test.</returns>
    internal static IReadOnlyList<string> Verify(
        int actualStatusCode, int expectedStatusCode,
        JToken actualBody, JToken? expectedBody,
        Matcher? matcher,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers);
}

public static class SemanticMatcher
{
    public static string? Apply(JToken actual, JToken? expected,                      // unchanged contract: first failure or null,
        Dictionary<string, string>? semantic,                                         // throws InvalidOperationException when the field
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers);            // is absent, removes matched fields from both

    internal readonly record struct SemanticFailure(string Message, bool FieldAbsent);

    internal static IReadOnlyList<SemanticFailure> Evaluate(JToken actual, JToken? expected,
        Dictionary<string, string>? semantic,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers);            // every spec; evaluated fields removed from both
}

public static class ResultMatcher
{
    public static MatchResult MatchResponseBody(JToken actualResponse, JToken? expectedResponse,   // signature unchanged
        Matcher? matcher, IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers = null);
    // Behaviour change: neither argument is modified; every failure is returned in MatchResult.Failures;
    // an absent semantic field returns a failed result instead of throwing InvalidOperationException.
}

public abstract class BaseTest
{
    protected virtual void Verify(HttpResponseMessage response, JToken actualResponseBody,   // signature unchanged
        JToken expectedResponseBody, TestApi testApi);
    // Throws ConfITAssertionException when ResponseVerifier returns any failure.
}
```

Failure texts (what the tests pin):
- Status: `Status code: expected 201 (Created), but the response was 400 (BadRequest)` (the name is left out when the number is not a defined `HttpStatusCode`).
- Semantic: the existing `field 'id' [isUuid]: <reason>` and `Semantic matcher '<spec>': field '<path>' was absent from the response`.
- Pattern: `field '<path>' [pattern <regex>]: value '<value>' does not match`, where `<path>` is the token path in the actual body (`address.city`, `errors[1].path`).
- Body presence and the diff: unchanged (`Response body mismatch:` blocks).

Build and gate contracts:
- `ConfIT.csproj`: no `FluentAssertions` reference. `ConfIT.UnitTest.csproj`: `<PackageReference Include="FluentAssertions" Version="7.2.0"/>`.
- `tools/check-package.sh <directory>`: exit 0 when the single `.nupkg` in the directory lists no `FluentAssertions` dependency for any target framework; exit 1 naming each offender; exit 2 when it cannot find or read a package.
- `make pack.check`: `dotnet pack src/ConfIT/ConfIT.csproj --configuration Release --output tmp/pack`, then `tools/check-package.sh tmp/pack`. It runs from the repository root (the `global.json` under `src/` is not read there). `.lattice/verification.yaml` gains stage `pack` after `integration`; `make ci` runs it.

Every Level 3 interaction maps to a Level 4 interface: status and body checks to `ResponseVerifier.Verify`; clone-and-collect to `MatchResponseBody` and `SemanticMatcher.Evaluate`; the throw to `BaseTest.Verify` and `ConfITAssertionException`; the package assertion to `check-package.sh`. Every interface is owned by one Level 2 component.

## Design Summary

**Components and locations:** `ConfITAssertionException` (public, root namespace, `src/ConfIT/`); `Matching/ResponseVerifier` (internal); `MatchResult.Failures`; `ResultMatcher` working on copies and collecting every failure; `SemanticMatcher.Evaluate` (internal) behind the unchanged public `Apply`; `BaseTest.Verify` delegating and throwing; `tools/check-package.sh`, `make pack.check` and the `pack` gate stage; FluentAssertions out of `ConfIT.csproj`, 7.2.0 into `ConfIT.UnitTest.csproj`.

**Key contracts:** `ResponseVerifier.Verify(actualStatus, expectedStatus, actualBody, expectedBody, matcher, customMatchers) → IReadOnlyList<string>`; `new ConfITAssertionException(IReadOnlyList<string>)` with `Failures`; `MatchResult.Failures` (defaults to `[Description]` for a failed result); one failure is the message alone, several get a count header and numbered entries.

**Architectural constraints:** `Matching` depends on `Model` and `Reporting` only; `BaseTest.Verify` keeps its signature; matching works on clones; definition errors still throw before the request; a pattern that addresses nothing is not a failure.

**Domain model decisions:** none — the library has no domain layer.

**Requirement drift check:** L4 consistent with the requirement spec — no overrides. (Two spec lines were corrected during design, before approval: an unmatched `pattern` stays silent, and a failing semantic field is excluded from the diff.)

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec. | Run policy: the roadmap stands in for the user at gates; the spec already fixes the capabilities. | A capabilities walk-through (adds nothing the spec does not say). |
| 2026-11-23 | [Level 2] `ResponseVerifier` exists although it has one caller today. | Five later features append checks to it and the plan names it the single seam; without it each of them grows `BaseTest`, the pipeline's hotspot. It is also testable without an HTTP exchange. | Inline in `BaseTest.Verify` (cheaper now, a rewrite at ASSERT-006). |
| 2026-11-23 | [Level 2] Failures are plain strings; no internal `VerificationFailure` type yet. **Deviates from the roadmap's wording (§3.1).** | Nothing in this feature distinguishes failures by kind, and `MatchResult.Failures` / `ConfITAssertionException.Failures` must be public, which a public type would widen. A record with a kind can be added internally when ASSERT-006/010 need it. | An internal `VerificationFailure(Kind, Text)` now (unused kind); a public one (API surface for no consumer). |
| 2026-11-23 | [Level 2] `SemanticMatcher.Apply` keeps its public contract (first failure or null; throws on an absent field; removes matched fields) and delegates to a new internal `Evaluate`. | `Apply` is public and pinned by two tests (`SemanticMatcherTests`); the roadmap changes behaviour only for `MatchResponseBody`. The wrapper is five lines. | Changing `Apply` too (edits a second test and breaks any direct caller); duplicating the matcher loop (two copies to keep in step). |
| 2026-11-23 | [Level 3] Every semantic-evaluated field is removed from the diff whether it passed or failed. | The spec requires that a wrong field is reported once; a failed semantic field left in the clones would reappear in the diff as an extra actual field. | Leave failures in the diff (duplicate noise). |
| 2026-11-23 | [Level 3] A pattern that addresses no field is not a failure. | Wildcard paths over empty arrays (`errors__*__path`) must keep passing; a typo in a pattern key stays silent exactly as today. Making it a failure would change outcomes the spec rules out (found while checking the design against `ResultMatcher`). | Fail on an unmatched pattern (changes passing suites). |
| 2026-11-23 | [Level 3] A failing pattern field is removed from the actual copy. | Today it stays and surfaces as `<absent>` in the diff; the pattern failure now carries it, so it is excluded to avoid reporting it twice. The test still fails, so outcomes are preserved. | Keep it in the diff as well (the `<absent>` noise the spec removes). |
| 2026-11-23 | [Level 3] The absent semantic field becomes a failure in `MatchResponseBody`, which edits one existing test: `ResultMatcherTests.MatchResponseBody_EmptyBodyAndOmittedExpectedWithSemanticMatcher_ThrowsNamingTheAbsentField` changes from `Throw<InvalidOperationException>` to a failed result whose message still contains `field 'id' was absent from the response`. | Roadmap §3.1; a throw aborts the collection that this feature exists to do. The assertion keeps the same message fragment and gains a check that the result failed. | Keep throwing (a second failure could never be reported alongside it). |
| 2026-11-23 | [Level 3] One failure is the message on its own; several get `"{n} verification failures:"` and numbered entries. | Every existing single-failure message stays recognisable (and the pipeline tests that match fragments keep passing), and the count only appears when it carries information. | A fixed header for every failure (changes every message). |
| 2026-11-23 | [Level 3] The status failure is collected, not thrown first. | The point of the feature; a status mismatch used to hide the body. Cost: a wrong status code now also shows the body diff against the error response, which is longer output for the same failing test. | Status first and stop (today). |
| 2026-11-23 | [Level 4] `ConfITAssertionException` derives from `Exception`, with one public constructor taking the failure list. | The library must not reference a test framework; xUnit reports any exception as a failed test. A single constructor keeps the surface small; ASSERT-010 can compose a new instance when it adds request context. | `XunitException` (a framework reference in `src/`); a public `string` constructor too (unneeded). |
| 2026-11-23 | [Level 4] `MatchResult.Failures` defaults to `[Description]` for a failed result built the old way. | `BodyPresence` and consumer code construct `new MatchResult(false, text)`; they stay valid and `Failures` stays coherent with `Description`. | An auto-property defaulting to empty (a failed result with no failures). |
| 2026-11-23 | [Level 4] `make pack.check` and the `pack` gate stage are added by FIX-003, with `tools/check-package.sh` holding the assertion. **Moves a line of the roadmap from TOOL-008.** | FIX-003's own acceptance criterion needs a check that can fail, and the plan puts FIX-003 first; TOOL-008 extends the same target later. The script lives in `tools/`, where shared executables go. | Wait for TOOL-008 (FIX-003 could not be proven); a one-off command in the Makefile (TOOL-008 would then replace it). |
| 2026-11-23 | [Level 4] The unit tests reference FluentAssertions 7.2.0 directly (CLAUDE.md already claims 7.2.0; the build resolves 8.10.0 through ConfIT today). | The roadmap's licence goal: the repository itself must not use the commercial version. 7.2.0 is Apache-2.0. If a unit test uses an API that exists only in 8, it is rewritten, not the version raised. | Stay on 8.10.0 in tests (keeps the licence question in the repository). |
| 2026-11-23 | [Checkpoint] User approved the design: the absent semantic field becomes a failure (one test edited), `make pack.check` and the `pack` stage move into FIX-003, no internal `VerificationFailure` yet. TOOL-008 is added to the run right after FIX-003. The release version is not decided: the CHANGELOG records the breaking changes under Unreleased and the user releases later. | User reply to the design checkpoint. | — |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Implementation] Characterization first: `VerificationPipelineTests` (13 cases through the pipeline harness) was written and green on the unchanged library (450 → 463 per framework) before any `src/` edit. After the swap, exactly one test failed — the approved absent-field one — and nothing else. | Foundation flow: pin today's outcomes, then change. | — |
| 2026-11-23 | [Implementation] `SemanticMatcher.Evaluate` removes an evaluated field from `expected` even when the response lacks it. | Otherwise an absent semantic field that the expected body also lists would be reported twice (absent, then `<missing>` in the diff). Covered by `MatchResponseBody_AbsentSemanticFieldThatTheExpectedBodyAlsoHas_IsReportedOnce`. | Leave it in the expected body (duplicate report). |
| 2026-11-23 | [Implementation] Property lookup for `pattern` and `ignore` is one shared `FindProperties` iterator, materialised before anything is removed. | The old `RemoveField` recursion removed while it walked; a shared finder lets the pattern step report each field it removes and keeps `ignore` behaviour identical (all existing `ResultMatcherTests` pass untouched). | Keep two copies of the traversal. |
| 2026-11-23 | [Implementation] An unknown matcher name in a later spec now throws from `Evaluate` even when an earlier spec already failed; the old `Apply` returned at the first failure without reaching it. | `ValidateSpecs` rejects unknown names before the request in the pipeline, so only a direct caller of the public `Apply` combining a failing spec with an invalid later one can see the difference. Not worth a stop-at-first mode in `Evaluate`. | A `stopAtFirst` flag on `Evaluate` (extra parameter for no pipeline caller). |
| 2026-11-23 | [Implementation] `make pack.check` prints the existing NuGet audit warnings (NU1902) for WireMock's transitive packages. | They are real and pre-existing; hiding them in one target would hide them from the person who runs it. | `-p:NoWarn=NU1902` on the pack. |
| 2026-11-23 | [Implementation] Gate on the finished tree: 7 stages passed — unit 499 on net9.0 and net10.0 (baseline 450), component 33, applauncher 7, integration 42 + rerun pass, pack. Negative proof: with FluentAssertions put back in `ConfIT.csproj`, `make pack.check` exits 1 naming the package. | AC proof. | — |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- No test framework and no assertion library referenced from `src/ConfIT`.
- `BaseTest` constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; `MatchResponseBody` and `MatchResult` positional shape: unchanged. Public API only gains members.
- Pass and fail outcomes of every existing test definition are unchanged; the example suites run with no edit.
- Characterization tests are green before any `src/` change; only the one test named in the Decisions Log may change an expectation.

## Key Files

- `src/ConfIT/ConfITAssertionException.cs` (new), `src/ConfIT/Matching/ResponseVerifier.cs` (new), `src/ConfIT/Matching/MatchResult.cs`, `ResultMatcher.cs`, `SemanticMatcher.cs`, `src/ConfIT/BaseTest.cs` (`Verify`), `src/ConfIT/ConfIT.csproj`
- `test/ConfIT.UnitTest/Pipeline/VerificationPipelineTests.cs`, `VerifyOverrideTests.cs`; `test/ConfIT.UnitTest/Util/ConfITAssertionExceptionTests.cs`, `MatchResultTests.cs`, `ResponseVerifierTests.cs`, `ResultMatcherFailureTests.cs`; `SemanticMatcherTests.cs` (`Evaluate` region); `ResultMatcherTests.cs` (one test renamed and changed to assert the failed result); `ConfIT.UnitTest.csproj` (FluentAssertions 7.2.0)
- `tools/check-package.sh` (new), `Makefile` (`pack.check`, `ci`), `.lattice/verification.yaml` (stage `pack`)
- Docs: `doc/failure-output.md`, `doc/test-execution-flow.md`, `CLAUDE.md`, `.lattice/insights/architecture.md` (progress log), `CHANGELOG.md`
