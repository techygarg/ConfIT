---
feature: Assertion Expressions and More Matchers
requirement_doc: .lattice/requirements/features/assert-008-assertion-expressions.md
created: 2026-11-23
status: complete
---

# ASSERT-008 — Assertion Expressions and More Matchers

> `matcher.assert` states facts about the response with a JSONPath and operators (`startsWith`, `gt`, `count`, `in`, `each` ...) over one document of `body`, `headers` and `statusCode`; asserted body values leave the exact comparison; five new built-in semantic matchers (`contains`, `startsWith`, `oneOf`, `isUrl`, `isBoolean`) share the operator code.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 7, response document in §3.3. Architecture rules: `Matching` depends on `Model`; one regex path, one semantic registry.

## Design: Level 1 -- Capabilities

Taken from [assert-008-assertion-expressions.md](../requirements/features/assert-008-assertion-expressions.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `AssertRule`, `Matcher.Assert` | new / modified | `Model/AssertRule.cs`, `Model/Matcher.cs` | One entry: `path`, `each`, and its operators captured as extension data | `Matcher`, `HeaderMatcher` |
| `ResponseDocument` | new, internal | `Model/ResponseDocument.cs` | The one `{ body, headers, statusCode }` object that `extract` and `assert` both address; headers lower-cased, first value | the private builder in `VariableExtractor` |
| `ResponseHeaders.ToDocument` | modified | `Model/ResponseHeaders.cs` | The lower-cased first-value header object | `VariableExtractor`'s header loop |
| `VariableExtractor` | modified | `Variable/VariableExtractor.cs` | Uses `ResponseDocument`; behaviour unchanged | existing |
| `AssertionOperators` | new, internal | `Matching/AssertionOperators.cs` | The operator vocabulary (a `["name"] =` dictionary the checker reads) and each operator's check on one value; shared with the new semantic matchers | `SemanticMatcher.BuiltIns` |
| `AssertionEvaluator` | new, internal | `Matching/AssertionEvaluator.cs` | `Validate` (definition errors, before the request) and `Evaluate` (a rule against the document) | `HeaderVerifier` |
| `SemanticMatcher` | modified | `Matching/SemanticMatcher.cs` | Five new built-ins | existing registry |
| `ResultMatcher` | modified | `Matching/ResultMatcher.cs` | The claiming rule: removes `$.body...` values the assertions select from both cloned bodies before the diff | semantic claim step |
| `ResponseVerifier` | modified | `Matching/ResponseVerifier.cs` | Builds the document; assertion failures after headers, before the body | existing |
| `VariableInjector` | modified | `Variable/VariableInjector.cs` | Injects `{{variable}}` into assertion operands and paths | existing injection targets |
| `BaseTest.RunTest` | modified | `BaseTest.cs` | `AssertionEvaluator.Validate` before the request | `ValidateSpecs` calls |
| Checker | modified | `tools/check-testcases.py` | Validates `matcher.assert`; operator names read from `AssertionOperators.cs` | `check_matchers` |

Challenged and rejected: an expression language (out of scope); operands that are paths (out of scope); a separate registry for operators vs semantic matchers (the five new matchers call the same operator code instead).

## Design: Level 3 -- Interactions

```mermaid
sequenceDiagram
    participant B as BaseTest.RunTest
    participant AE as AssertionEvaluator
    participant RV as ResponseVerifier
    participant RM as ResultMatcher
    B->>AE: Validate(rules) — unknown operator, missing path/operator, wrong operand type: throws before the request
    B->>RV: verify (after the response)
    RV->>RV: status failure; header failures
    RV->>AE: Evaluate(rules, ResponseDocument(actual))
    AE-->>RV: assertion failures
    RV->>RM: MatchResponseBody(actual body, expected, matcher)
    RM->>RM: semantic, pattern, ignore; then CLAIM: remove selected $.body values from both clones
    RM->>RM: subset/array order; diff
```

Rules:
1. **The document** is `{ body, headers, statusCode }`, built from the original actual body (copied), so assertions see every field even when matching removes some.
2. **An entry** is evaluated by selecting `path` with JSONPath (`SelectTokens`, no error on no match). Without `each`: zero selected values fail ("selected no value"), one is checked, more than one is a definition error naming the path, the count and `each`. With `each`: every selected value must satisfy every operator; zero selected passes.
3. **Operators** (`exists`, `eq`, `ne`, `gt`, `gte`, `lt`, `lte`, `contains`, `in`, `matches`, `startsWith`, `endsWith`, `count`) all apply to each selected value; `each` is a flag, not an operator. `exists` takes `true` (default) or `false` and works on the selection itself.
4. **Type rules**: `eq`/`ne` compare type and value; string operators are ordinal and case-sensitive; numeric operators on a non-number fail naming the actual type, never throw; `count` needs an array.
5. **Claiming**: for an entry whose path starts `$.body`, the selected values' properties are removed from the cloned actual and expected bodies (a placeholder in the expected body is dropped), so a field is never judged twice; `ignore` on the same field is harmless; a header or status entry never touches the body comparison; the bare `$.body` path claims nothing.
6. **Order of failures**: status, headers, assertions (rule order), body.
7. **Validation before the request** (`AssertionEvaluator.Validate`): a missing `path`, no operator, an unknown operator (names it and lists the valid ones), `count` not a non-negative integer, `gt/gte/lt/lte` not a number, `in` not a list, `matches` not a valid regex, `exists` not a boolean.
8. **The new semantic built-ins** reuse the operator checks: `contains(x)`, `startsWith(x)`, `oneOf(a,b,c)` (compares the value's text), `isUrl` (an absolute `http`/`https` URL), `isBoolean` (a JSON boolean, so `"true"` fails). A custom matcher with one of those names now fails the existing conflict check.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;

public class AssertRule
{
    public string Path { get; set; } = string.Empty;           // JSONPath over the response document: $.body.id, $.headers.location, $.statusCode
    public bool Each { get; set; }                              // every selected value must satisfy the operators
    [JsonExtensionData] public IDictionary<string, JToken> Operators { get; set; } = new Dictionary<string, JToken>();
}
public class Matcher { public List<AssertRule>? Assert { get; set; } }

internal static class ResponseDocument
{
    internal static JObject Create(int statusCode, JToken body, ResponseHeaders headers);   // { body, headers, statusCode }
}
// ResponseHeaders.ToDocument(): JObject of lower-cased name -> first value

namespace ConfIT.Matching;

internal static class AssertionOperators
{
    // vocabulary read by tools/check-testcases.py:  ["exists"], ["eq"], ["ne"], ["gt"], ["gte"], ["lt"], ["lte"],
    //                                                ["contains"], ["in"], ["matches"], ["startsWith"], ["endsWith"], ["count"]
    internal static bool IsOperator(string name);
    internal static IReadOnlyCollection<string> Names { get; }
    internal static string? Check(string name, JToken actual, JToken operand);   // null when it holds, else the reason
    internal static string? ValidateOperand(string name, JToken operand);        // null when usable, else why not
}

internal static class AssertionEvaluator
{
    internal static void Validate(IEnumerable<AssertRule>? rules);               // ArgumentException before the request
    internal static IReadOnlyList<string> Evaluate(IEnumerable<AssertRule>? rules, JObject document);
    internal static IEnumerable<string> BodyPaths(IEnumerable<AssertRule>? rules);   // paths relative to the body, for claiming
}
```

```yaml
matcher:
  assert:
    - path: $.body.age
      gte: 1
      lt: 100
    - path: $.headers.location
      startsWith: /api/user/
    - path: $.body.items
      count: 3
    - path: $.body.items[*].age
      each: true
      gt: 18
    - path: $.body.id
      eq: "{{userId}}"
    - path: $.body.deletedAt
      exists: false
```

Failure texts:
- `Assert $.body.name startsWith "Bo": expected "Bo", actual "Alice"`
- `Assert $.body.items count 3: expected 3, actual 2`
- `Assert $.body.name gt 5: the value is a string, not a number (actual "abc")`
- with `each`: `Assert $.body.items[*].age gt 18 (at $.body.items[1].age): expected 18, actual 17`
- `Assert $.body.id eq 5: the path selected no value`
- definition errors: `matcher.assert path '$.body.items[*].age' selected 2 values; add 'each: true' to require every one to satisfy the operators` and `Unknown assertion operator 'startWith' in matcher.assert for path '$.body.name'. Valid operators: exists, eq, ...`.

Every Level 3 interaction maps to a Level 4 interface; each is owned by one Level 2 component.

## Design Summary

**Components and locations:** `Model/AssertRule.cs`, `Model/ResponseDocument.cs`, `ResponseHeaders.ToDocument`, `Matching/AssertionOperators.cs`, `AssertionEvaluator.cs`, `SemanticMatcher` (five built-ins), `ResultMatcher` (claiming), `ResponseVerifier`, `VariableInjector`, `BaseTest` (validation), checker.

**Key contracts:** the spelling above; operator semantics and failure texts; report order status → headers → assertions → body; claiming for `$.body` paths.

**Architectural constraints:** public `MatchResponseBody` / `MatchResult` shapes unchanged (assertions travel on `Matcher.Assert`); one registry; no new dependency; `extract` unchanged.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with requirement spec — no overrides; the spec's open question on YAML spelling is resolved here.

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec; the user delegated decisions. | Run policy. | — |
| 2026-11-23 | [Level 2] YAML spelling: operators are sibling keys of `path`; `each: true` is a flag; `exists` takes `true`/`false`. | Reads as "this path, these checks"; captured by `[JsonExtensionData]` so no operator has to be modelled twice; resolves the spec's open question. | Operators nested under an `operators:` key (one more level for every entry). |
| 2026-11-23 | [Level 2] `ResponseDocument` is built once for `extract` and `assert`. | Roadmap §3.3: one path means the same thing in both. `VariableExtractor` keeps its behaviour and its tests. | Two builders (drift). |
| 2026-11-23 | [Level 3] Assertions run on a copy of the original body and the claiming rule removes values from the cloned bodies in `ResultMatcher`. | A claimed field must still be visible to its own assertion and to other assertions; the body matcher only ever sees clones. | Evaluate after claiming (the asserted value would be gone). |
| 2026-11-23 | [Level 3] Claiming applies to `$.body...` paths by removing the selected properties; an array element selected directly (`$.body.items[0]`) and the bare `$.body` claim nothing. | Removing an array element would shift every later position; the bare body cannot be removed from itself. Both cases remain assertable, just not claimed. | Remove array elements (shifts positions). |
| 2026-11-23 | [Level 3] `oneOf` compares the value's text; `in` compares type and value. | The semantic-matcher parameter is text; `in` has typed operands from YAML. | Make `oneOf` typed (cannot express a number). |
| 2026-11-23 | [Level 3] A multi-value path without `each` is a definition error raised during evaluation (after the response); an unknown operator or bad operand is raised before the request. | The selection count is only known against a response; everything else is knowable from the definition (spec scenario 4). | Evaluate-time for all (an unknown operator would cost a request). |
| 2026-11-23 | [Level 4] Report order is status, headers, assertions, body. | Assertions are short lines about the envelope or chosen values; the body diff is long. | Assertions last. |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Implementation] A claimed field also leaves a failing assertion's body diff: a test whose only check of `name` is an assertion that fails reports that assertion once, not also a body mismatch. | Follows from the claiming rule; found when a test that asserted `$.body.name` and expected a different name saw no body failure. The test was rewritten to assert a different field. | Keep claimed fields in the diff when their assertion fails (double report, the thing claiming exists to prevent). |
| 2026-11-23 | [Implementation] Date-like JSON strings arrive as `Date` tokens (Newtonsoft's default), so text operators on them fail with "the value is a date". Documented; `isIsoDateTime` or `pattern` is the tool. | Re-parsing every response body without date handling would change `ResponseBodyReader` for every feature; out of scope. | Convert dates back to text in the document (loses the original formatting). |
| 2026-11-23 | [Implementation] An `exists` entry may use a multi-value path without `each` (it is about the selection, not each value); every other operator needs `each` there. | `exists: true` over `items[*]` reads naturally; requiring `each` would make no sense for it. | Always require `each`. |
| 2026-11-23 | [Implementation] `tools/check-testcases.py` rejects a `[*]`/`..`/filter path without `each: true` statically, besides the runtime error. | The author finds out before running. | Runtime error only. |
| 2026-11-23 | [Implementation] Gate on the finished tree: 7 stages passed — unit 730 on both frameworks (baseline 631), component 44, applauncher 7, integration 53 + rerun pass, pack. `HttpReadinessProbeTests` flaked once on net9.0 and passed on rerun, per the logged policy. | — | — |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- A test that uses neither `matcher.assert` nor the new matcher names behaves exactly as before.
- A custom matcher named like a new built-in now throws (the existing conflict check); recorded in the CHANGELOG, as is the `isUrl` correction.

## Key Files

- `src/ConfIT/Model/AssertRule.cs`, `ResponseDocument.cs`, `ResponseHeaders.cs`, `Matcher.cs`; `src/ConfIT/Matching/AssertionOperators.cs`, `AssertionEvaluator.cs`, `SemanticMatcher.cs`, `ResultMatcher.cs`, `ResponseVerifier.cs`
- `src/ConfIT/Variable/VariableExtractor.cs`, `VariableInjector.cs`; `src/ConfIT/BaseTest.cs`; `tools/check-testcases.py`
- `example/User.ComponentTests/TestCase/11-assertions.yaml`, `example/User.IntegrationTests/TestCase/14-assertions.yaml`
- Docs: `doc/matchers-and-patterns.md`, `doc/test-file-format.md`, `doc/failure-output.md`; `CHANGELOG.md`, `CLAUDE.md`
