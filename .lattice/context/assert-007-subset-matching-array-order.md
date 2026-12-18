---
feature: Subset Matching and Unordered Arrays
requirement_doc: .lattice/requirements/features/assert-007-subset-matching-array-order.md
created: 2026-11-23
status: complete
---

# ASSERT-007 — Subset Matching and Unordered Arrays

> `matcher.mode: subset` ignores response fields the expectation does not mention, at every depth; `matcher.arrayOrder: any` matches arrays as multisets. Both can be set per test or as suite defaults, and failures stay field-level.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 6. Architecture rules: `Matching` depends on `Model` and `Reporting`; matching works on clones and never changes its inputs (FIX-003).

## Design: Level 1 -- Capabilities

Taken from [assert-007-subset-matching-array-order.md](../requirements/features/assert-007-subset-matching-array-order.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `Matcher.Mode`, `Matcher.ArrayOrder` | modified | `src/ConfIT/Model/Matcher.cs` | The two settings as written in the test (text) | existing `Matcher` |
| `MatchSettings` | new, internal | `src/ConfIT/Matching/MatchSettings.cs` | Parses and validates the two settings; the allowed values are dictionaries the checker reads | `SemanticMatcher`'s `BuiltIns` pattern for checker-readable vocabularies |
| `BodyAligner` | new, internal | `src/ConfIT/Matching/BodyAligner.cs` | On the cloned bodies: prunes extra actual properties (subset) and lines array elements up with their expected counterparts (any order), reporting elements without a counterpart | the clone-and-mutate pipeline of `ResultMatcher` |
| `ResultMatcher` | modified | `src/ConfIT/Matching/ResultMatcher.cs` | Runs `BodyAligner` after `semantic`/`pattern`/`ignore` and before the diff | existing step order |
| `DeltaFormatter` | unchanged (see Decisions Log) | `src/ConfIT/Matching/DeltaFormatter.cs` | Was to render array moves; JsonDiffPatch emits no move operation for these arrays | — |
| `MatcherConfig` and the two config classes | new / modified | `Config/MatcherConfig.cs`, `ComponentConfig.cs`, `IntegrationConfig.cs`, `SuiteConfiguration.cs` (validation), `SuiteConfig.cs`, `SuiteConfigurationExtensions.cs` | `<section>.matcher.{mode,arrayOrder}` suite defaults, validated when loaded | `redactHeaders` / `filter` |
| `BaseTest.RunTest` | modified | `src/ConfIT/BaseTest.cs` | Fills the resolved test's matcher with the suite defaults where the test set nothing | existing injected copy |
| `TestReader` | modified | `src/ConfIT/Reader/TestReader.cs` | Rejects an invalid test-level value when the file is loaded | `DependencyValidator` call |
| Checker | modified | `tools/check-testcases.py` | Accepts the keys, rejects other values (allowed values read from `MatchSettings.cs`) | `check_matchers` |

Challenged and rejected: enums on the model (an invalid value would fail inside the JSON deserializer without the key and the allowed values named); a path-scoped mode (out of scope); using JsonDiffPatch's own object-hash array matching (it would hide which field differs, the failure-output requirement); an `ignoreExtraFields` flag on `ignore` (a different concept).

```mermaid
graph TD
    ResultMatcher --> MatchSettings
    ResultMatcher --> BodyAligner
    BodyAligner --> MatchSettings
    ResultMatcher --> DeltaFormatter
    BaseTest --> MatchSettings
    TestReader --> MatchSettings
    SuiteConfiguration --> MatchSettings
```

## Design: Level 3 -- Interactions

Body matching, after FIX-003's steps for `semantic`, `pattern` and `ignore` (which remove fields from the clones):

```mermaid
sequenceDiagram
    participant RM as ResultMatcher
    participant S as MatchSettings
    participant A as BodyAligner
    participant D as JsonDiffPatch
    RM->>S: From(matcher) validate mode and arrayOrder
    alt subset or any-order
        RM->>A: Align(actual clone, expected clone)
        A->>A: objects: subset removes actual properties the expected lacks, recurse on shared ones
        A->>A: arrays, ordered: recurse position by position
        A->>A: arrays, any order: pair, reorder actual, drop unpaired, recurse on pairs
        A-->>RM: failures for unpaired elements
    end
    RM->>D: Diff(actual, expected) in Simple text mode
    D-->>RM: delta
    RM->>RM: failures = semantic, pattern, alignment, diff
```

Array pairing under `arrayOrder: any`, for expected elements E and actual elements A:
1. **Exact pairing**: `Matches(a, e)` — recursive, mode- and order-aware — gives a compatibility matrix; a maximum bipartite matching (augmenting paths) assigns each expected element a distinct actual element, so duplicates count and one actual element can serve only one expected element.
2. **Near pairing** for the leftovers: unmatched expected and unmatched actual elements are paired greedily by similarity (the number of equal scalar values at corresponding paths), only when the similarity is above zero. The pair is then diffed field by field, so the failure names the element and the field (`n: expected a, actual X`).
3. **Unpaired** expected elements are removed from the expected clone and reported (`expected element has no counterpart in the response`); unpaired actual elements are removed from the actual clone and reported (`the response has an element that was not expected`). The remaining arrays line up position by position.

Rules:
1. `strict` + `ordered` (the defaults) skip the aligner entirely: behaviour identical to today.
2. **Subset**: an actual property absent from the expected object is removed (any depth, inside arrays too); an expected property missing from the actual stays and is reported by the diff as missing, including an expected `null`; array lengths are kept (extra elements are a failure).
3. **A scalar or type mismatch** is left to the diff. Where expected is an object and actual is not (or the reverse), nothing is pruned.
4. **Array moves** in the default ordered mode come from JsonDiffPatch's delta and are rendered as a move with the original (response) and new (expected) position.
5. **Setting resolution**: the test's own `matcher` value, else the suite default (applied by `BaseTest` to the resolved copy), else the built-in (`strict`, `ordered`).
6. **Validation**: an unknown value names the key and lists the allowed ones, at config load (suite defaults), at file load (test-level values, `TestReader`) and again as a definition error before the request if a custom path built a bad matcher.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;
public class Matcher
{
    public string? Mode       { get; set; }    // "strict" (default) | "subset"
    public string? ArrayOrder { get; set; }    // "ordered" (default) | "any"
    // + Ignore, Pattern, Semantic, Headers (existing)
}

namespace ConfIT.Matching;

internal readonly record struct MatchSettings(bool Subset, bool AnyOrder)
{
    internal static MatchSettings From(Matcher? matcher);                 // throws InvalidDataException: key + allowed values
    internal static void Validate(string? mode, string? arrayOrder, string whereDescription);   // same check, message names the location
    internal bool IsDefault { get; }                                      // strict + ordered
}
// vocabularies, read by tools/check-testcases.py:  Modes = { ["strict"] = false, ["subset"] = true },
//                                                   ArrayOrders = { ["ordered"] = false, ["any"] = true }

internal static class BodyAligner
{
    /// <summary>Changes both clones so a plain diff compares what matters; returns one failure per unpaired array element.</summary>
    internal static IReadOnlyList<string> Align(JToken actual, JToken expected, MatchSettings settings);
}
```

```csharp
namespace ConfIT.Config;
public sealed class MatcherConfig { public string? Mode { get; set; } public string? ArrayOrder { get; set; } }
public sealed class ComponentConfig   { public MatcherConfig? Matcher { get; set; } }
public sealed class IntegrationConfig { public MatcherConfig? Matcher { get; set; } }
public class SuiteConfig { public string? MatcherMode { get; set; } public string? MatcherArrayOrder { get; set; } }
```

`suite.config.yaml`:

```yaml
component:            # and each integration environment
  matcher:
    mode: subset       # strict | subset
    arrayOrder: any    # ordered | any
```

Failure texts:
- `Array 'items': expected element has no counterpart in the response: {"id":3}`
- `Array 'items': the response has an element that was not expected: {"id":1}`
- Move (default order): path `items` then `element moved: response position 0, expected position 2`.
- Invalid value: `'matcher.mode' must be one of [strict, subset]. Got: 'loose'` (with the file and key location for config and test files).

Every Level 3 interaction maps to a Level 4 interface; each interface is owned by one Level 2 component.

## Design Summary

**Components and locations:** `Matcher.Mode/ArrayOrder`, `Matching/MatchSettings.cs`, `Matching/BodyAligner.cs`, `ResultMatcher` (aligner step), `DeltaFormatter` (moves), `Config/MatcherConfig.cs` + config classes + `SuiteConfig`, `BaseTest` (suite defaults), `TestReader` (load validation), `tools/check-testcases.py`.

**Key contracts:** the two settings and their allowed values; pairing rules (exact bipartite, then near by similarity, then unpaired); the failure texts; the default path is untouched.

**Architectural constraints:** works on clones; public `MatchResponseBody` signature unchanged (settings travel on `Matcher`); no new dependency; example suites never default to subset.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with requirement spec — no overrides.

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec; the user delegated decisions. | Run policy. | — |
| 2026-11-23 | [Level 2] The settings are strings on `Matcher`, parsed by `MatchSettings`. | A bad value must fail with the key and the allowed values named, which a deserializer error does not do. | Enums with converters. |
| 2026-11-23 | [Level 2] A separate `BodyAligner` runs on the clones before the diff instead of configuring JsonDiffPatch. | JsonDiffPatch's object-hash array matching produces whole-element add/remove deltas, which loses the field-level output the spec requires (its defer trigger); aligning first leaves the diff with same-position pairs. | JsonDiffPatch `ObjectHash` (hides which field differs). |
| 2026-11-23 | [Level 3] Exact pairing is a maximum bipartite matching, not first-fit. | Under subset one actual element can satisfy several expected ones (`{a:1}` and `{a:1,b:2}` against `{a:1,b:2}`, `{a:1,b:3}`); first-fit can fail on a pairing that exists. | Greedy first-fit (wrong answers). |
| 2026-11-23 | [Level 3] Near pairing only above zero similarity; otherwise the elements are reported as unpaired. | Pairing unrelated elements would print a diff of two unrelated objects, which is noise; two lines naming the unpaired elements say more. | Always pair leftovers by position. |
| 2026-11-23 | [Level 3] Unpaired elements are reported as their own failure lines and removed from the clones, so the diff only sees aligned pairs of equal count. | A hole cannot be represented in a JSON array, and leaving the elements in would shift every later position and report spurious differences. | Placeholder tokens (visible in the diff output). |
| 2026-11-23 | [Level 3] An expected `{}` under `subset` matches any object. | It is the direct consequence of "extra fields are ignored"; documented so authors who want "an empty object" keep `strict`. | Special-casing empty expectations. |
| 2026-11-23 | [Level 4] Suite defaults are applied by `BaseTest` to the resolved copy of the test's matcher before verification. | Keeps `ResultMatcher.MatchResponseBody`'s signature and `MatchResult` unchanged (the spec's constraint) and uses the clone `VariableInjector` already makes, so the test definition itself is never changed. | A new `MatchResponseBody` overload carrying defaults (every caller must pass them). |
| 2026-11-23 | [Level 4] Test-level values are validated when `TestReader` loads the file, with an `InvalidDataException`. | The spec says loading fails; `DependencyValidator` is the existing precedent. A bad value fails every test of the file at collection time, as a bad `depends` does. | Fail only when the test runs (later, and per test). |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Implementation] `DeltaFormatter` is unchanged and moves are found by `BodyAligner.DetectMoves` instead. | Probed JsonDiffPatch for `[1,2,3]` → `[2,3,1]`, string arrays and arrays of objects: it never emits a move (`["", index, 3]`); scalars come out as a delete plus an add, objects as position-by-position modifications. A delta-only renderer could not produce the required "an element moved: response position 0, expected position 2". `DetectMoves` runs only after the diff already failed: an element deep-equal to an expected element at another index is reported as a move and put at its expected index in the actual clone, so the re-run diff shows only what really differs. Passing runs never reach it. | Teach `DeltaFormatter` to pair deletes and adds (scalars only); JsonDiffPatch `ObjectHash` (changes every array diff). |
| 2026-11-23 | [Implementation] A pair formed by similarity (no exact match) gets its own line naming the expected element and its closest response element before the field-level diff. | Review: the spec asks the failure to identify "the element with `id` 1"; the diff path alone says `[0].n`, a position in the expected body. | Rely on the position (does not name the element). |
| 2026-11-23 | [Implementation] An unknown matcher value is also checked before the request in `RunTest` (after the suite defaults are applied). | `TestReader` and `SuiteConfiguration` reject bad values on load, but a hand-built `TestCase` skips both; a definition error should not surface after a request was sent. | Rely on load-time validation only. |
| 2026-11-23 | [Implementation] Examples extract `subsetUserId`, not `userId`. | The checker flagged that a second test extracting `userId` makes the existing `{{userId}}` of `01-user-lifecycle` ambiguous on paper; a unique name keeps every earlier file valid. | Full-prefix references (the old short references would still be flagged). |
| 2026-11-23 | [Implementation] Gate on the finished tree: unit 631 on both frameworks (baseline 580), component 40, applauncher 7, integration 49 + rerun pass, pack; plus a 13-case `RelaxedMatchingTests`, `MatchSettingsTests`, load-time tests in `TestReaderTests`/`SuiteConfigurationTests` and suite-default pipeline tests. | — | — |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- With neither setting anywhere, matching behaves exactly as before; no example suite default turns on subset.
- Matching changes neither the expected nor the actual body it is given.
- Failure output stays field-level under both settings.

## Key Files

- `src/ConfIT/Model/Matcher.cs`; `src/ConfIT/Matching/MatchSettings.cs`, `BodyAligner.cs`, `ResultMatcher.cs`, `DeltaFormatter.cs`
- `src/ConfIT/Config/MatcherConfig.cs`, `ComponentConfig.cs`, `IntegrationConfig.cs`, `SuiteConfig.cs`, `SuiteConfiguration.cs`; `src/ConfIT/Extension/SuiteConfigurationExtensions.cs`
- `src/ConfIT/BaseTest.cs`, `src/ConfIT/Reader/TestReader.cs`
- `example/User.ComponentTests/TestCase/10-subset-and-array-order.yaml`, `example/User.IntegrationTests/TestCase/13-subset-and-array-order.yaml`
- `tools/check-testcases.py`; docs `doc/matchers-and-patterns.md`, `doc/failure-output.md`, `doc/suite-setup.md`; `CHANGELOG.md`, `CLAUDE.md`
