---
feature: Assertion Expressions and More Matchers
epic: Remove the Capability Ceiling
status: approved
priority: P1
depends_on: [ASSERT-007]
personas: [component-test-author, integration-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [ASSERT-008] Assertion Expressions and More Matchers

## Problem Statement

A test can state only what exact values, `pattern` and the 11 built-in semantic matchers (`isUuid`, `isEmail`, `greaterThan`, `hasLength`, ...) can say. There is no way to assert that a `Location` header starts with `/api/user/`, that a status is one of `done` or `failed`, that a list has exactly 3 items, that every item's age is above 18, or that an id equals a value extracted by an earlier test. Authors either `ignore` the field, which discards the assertion, or drop into C# `ITestProcessor` code, which defeats the declarative workflow. The 3.0.0 CHANGELOG also lists `isUrl` among shipped matchers although it is not one of the 11 built-ins.

## User / Personas

**integration-test-author** — a QA engineer asserting facts about a deployed service's responses (headers, collection sizes, value ranges) with no access to the service source and no appetite for writing C# glue.

**component-test-author** — a developer who wants a response check to say what it means ("every item is adult", "status is terminal") instead of encoding it as a regular expression or leaving the field unchecked.

## Scope

**In scope:**
- `matcher.assert`: a list of entries, each with a JSONPath `path` and one or more operators, evaluated against the response as one document with `body`, `headers` and `statusCode` (and `bodyText` once ASSERT-009 adds it), using the same JSONPath as `extract` (for example `$.body.id`, `$.headers['location']`)
- Operators: `exists`, `eq`, `ne`, `gt`, `gte`, `lt`, `lte`, `contains`, `in`, `matches`, `startsWith`, `endsWith`, `count`, `each`
- Several operators in one entry must all pass
- A path that selects several values without `each` is a definition error
- Operand values are variable-injected, so `eq` can compare with an extracted `{{userId}}`
- Body values an assertion selects are removed from the exact body comparison, as semantic matchers do today (the "claiming rule")
- A failing assertion is reported with its path, operator, expected operand and actual value, in the single failure list
- New built-in semantic matchers `contains`, `startsWith`, `oneOf`, `isUrl` and `isBoolean`, which behave like the corresponding operators
- CHANGELOG notes: a custom matcher named like a new built-in now throws, and the 3.0.0 line that lists `isUrl` as shipped is corrected

**Out of scope:**
- A general expression language or scripting (arithmetic, conditionals, function calls). Operands are literals or injected variables.
- Comparing two response paths with each other. The right-hand side of an operator is never a path.
- Changing or removing the 11 existing built-in matchers or how `pattern` and `ignore` behave.
- Subset and array-order settings (ASSERT-007) and JSON Schema validation (ASSERT-004).
- Verifying calls made to mocked dependencies (MOCK-001) or response time (ASSERT-005).

## Boundary Conditions

- `eq` and `ne` compare JSON type and value: the number `42` does not equal the string `"42"`. String comparison, and `contains`, `startsWith`, `endsWith`, are ordinal and case-sensitive.
- `gt`, `gte`, `lt` and `lte` apply to numbers. Applied to any other type, the assertion fails and names the actual type; it does not throw.
- `contains` on a string tests for a substring; on an array it tests for an element. `in` tests that the value equals one of the listed operands. `matches` uses regular-expression matching as `pattern` does. `count` compares the number of elements of an array.
- `each` states that the path selects several values, and every selected value must satisfy the entry's operators. When the path selects no values, `each` passes; an author who needs elements to exist uses `count` or `exists`.
- `$.bodyText` is addressable only after ASSERT-009 ships. Until then paths address `$.body`, `$.headers` and `$.statusCode`.
- Header names in the document are lower-cased, as `extract` already does (`$.headers.location`).
- A test that checks a JSON response only through `matcher.assert` states `body: {}`, adding `matcher.mode: subset` when the response has other fields. An omitted `body` keeps the meaning FIX-002 gives it, "expect an empty body".
- An assertion that also appears in an `ignore` entry for the same field is evaluated once and causes no error.
- Operand injection uses the existing `{{variable}}` model: a whole-value reference keeps its JSON type.

## Assumptions

- ASSERT-007 is in place: subset mode and array-order settings exist, and matching does not mutate its inputs.
- FIX-003's single failure list exists, so assertion failures join status, body and header failures.
- The 11 built-in semantic matchers stay as they are. The five new ones add to them.
- Authors read an entry as "this path, these checks". The exact YAML spelling is fixed at the design checkpoint (see Open Questions); the scenarios below describe path, operator and operand.

## Scenarios

### Scenario 1: Author asserts values with operators

A test checks a few facts about the body, a header or an extracted value without listing the rest of the response. Unless a criterion says otherwise, the test's expected body is `{}` and `matcher.mode` is `subset`, so only the asserted values decide the outcome.

**Acceptance Criteria:**
- Given an assert entry on `$.body.name` with `startsWith` `Al` and a response body `{ name: Alice }`, when the response is verified, then the test passes
- Given an assert entry on `$.headers.location` with `startsWith` `/api/user/` and a response carrying `Location: /api/user/42`, when the response is verified, then the test passes
- Given an earlier test extracted `userId` as the number `42` and an assert entry on `$.body.id` with `eq` `{{userId}}`, when the response body is `{ id: 42 }`, then the test passes
- Given an assert entry on `$.body.age` with `gte` `1` and `lt` `100` and a response body `{ age: 30 }`, when the response is verified, then the test passes
- Given the same entry and a response body `{ age: 150 }`, when the response is verified, then the test fails and the failure names `lt`, not `gte`
- Given an assert entry on `$.body.status` with `in` `[done, failed]` and a response body `{ status: done }`, when the response is verified, then the test passes

### Scenario 2: Author asserts on collections

A test checks the size of a list, membership, and a rule that every element must satisfy. As in Scenario 1, the expected body is `{}` and `matcher.mode` is `subset` unless a criterion says otherwise.

**Acceptance Criteria:**
- Given an assert entry on `$.body.items` with `count` `3` and a response whose `items` array has 3 elements, when the response is verified, then the test passes
- Given an assert entry on `$.body.tags` with `contains` `admin` and a response body `{ tags: [user, admin] }`, when the response is verified, then the test passes
- Given an assert entry on `$.body.items[*].age` with `each` and `gt` `18` and a response where every age is above 18, when the response is verified, then the test passes
- Given the same entry and a response where the second item's age is `17`, when the response is verified, then the test fails and the failure identifies the second item and the actual value `17`
- Given an assert entry with `each` on a path that selects no values, when the response is verified, then the test passes

### Scenario 3: Asserted body values leave the exact comparison

An assertion replaces the need to list or ignore the field it checks, so a field is never judged twice.

**Acceptance Criteria:**
- Given `strict` mode, an expected body `{ name: Alice }`, an actual body `{ id: 42, name: Alice }` and an assert entry on `$.body.id` with `gt` `0`, when the response is verified, then the test passes and `id` is not reported as an unexpected field
- Given an expected body `{ id: 0, name: Alice }` with the placeholder `0` for the asserted field, an actual body `{ id: 42, name: Alice }` and the same assert entry, when the response is verified, then the test passes and the placeholder is not compared with `42`
- Given the same actual body and an assert entry on `$.body.id` with `gt` `100`, when the response is verified, then the failure lists that assertion once and does not also report `id` as an unexpected field
- Given an assert entry on `$.body.id` and an `ignore` entry for the same field, when the response is verified, then the test passes without error
- Given an assert entry on `$.headers.location`, when the response is verified, then the body comparison is unaffected

### Scenario 4: Failures and definition errors name the problem

A wrong assertion, a wrong type or a malformed entry produces a message that tells the author what to fix. As in Scenario 1, the expected body is `{}` and `matcher.mode` is `subset` unless a criterion says otherwise.

**Acceptance Criteria:**
- Given an assert entry on `$.body.name` with `startsWith` `Bo` and a response body `{ name: Alice }`, when the response is verified, then the failure lists the path `$.body.name`, the operator `startsWith`, the expected operand `Bo` and the actual value `Alice`
- Given an assert entry on `$.body.items` with `count` `3` and a response whose `items` array has 2 elements, when the response is verified, then the failure shows expected `3` and actual `2`
- Given an assert entry on `$.body.name` with `gt` `5` and a response body `{ name: abc }`, when the response is verified, then the assertion fails naming the actual type `string`, and no unhandled exception is raised
- Given an assert entry on `$.body.items[*].age` without `each` and a response with two items, when the test runs, then it fails with an error that names the path, states that it selected 2 values and says `each` is required
- Given an assert entry that names the operator `startWith`, when the test runs, then it fails with an error that names the operator and lists the valid operators, before the request is sent

### Scenario 5: Author uses the new built-in semantic matchers

Five named matchers are added beside the 11 existing ones, with the same pass/fail behaviour as the matching operators.

**Acceptance Criteria:**
- Given an expected body of `{}`, a response body `{ name: Alice, title: Alpha, status: done, site: "https://example.com/a", active: true }` and `matcher.semantic` rules `name: contains(lic)`, `title: startsWith(Al)`, `status: oneOf(done,failed)`, `site: isUrl` and `active: isBoolean`, when the response is verified, then the test passes
- Given the same expected body and rules, and one field value that violates its rule, each of `Bob` for `name`, `Bravo` for `title`, `pending` for `status`, `not a url` for `site` and the string `"true"` for `active`, when the response is verified, then the test fails and the failure names the field and the matcher
- Given a consumer-registered custom matcher named `contains`, when a test that uses `matcher.semantic` runs, then it fails with the existing "conflicts with a built-in matcher name" error naming `contains`

## Implementation Notes

1. Assertion entries over the response document — path plus operators for body, headers and status, with injected operands and a readable failure.
2. Collection operators — `count`, `each` and the definition error for a multi-value path without `each`.
3. Claiming rule — asserted body values leave the exact comparison without conflicting with `ignore` or subset mode.
4. New built-in matchers that share the operator behaviour, and the CHANGELOG corrections.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged.
- `ResultMatcher.MatchResponseBody` and `MatchResult` keep their current public shape. Assertions need headers and status, so they reach matching through added overloads or init-only members, never through changed signatures.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API (overloads only).
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency.
- `matcher.assert` and the new matcher names are optional additions. A test file that does not use them behaves exactly as it does today.
- `extract` keeps its behaviour. Assertions use the same JSONPath dialect and the same response document, so one path means the same thing in both.
- The built-in matcher names and the operator vocabulary are declared as `["name"] =` dictionaries in `src/ConfIT/`, so `tools/check-testcases.py` reads them instead of hardcoding names. The checker reports 0 errors on all three example suites and flags an unknown matcher or operator.
- The semantic-matcher registry stays single: built-ins plus `SuiteConfig.CustomMatchers`, with the existing conflict check extended to the new names.
- Example coverage: new numbered, block-style YAML cases in both `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/` using `/api/examples/1` and `/api/examples/3`, a header `startsWith`, and `eq` with `{{userId}}`; each registered in its csproj. No JSON, no new example test class, no existing expectation edited.
- Negative paths (failure text, wrong operand type, definition errors) are proven in the unit-test pipeline harness, not in the example suites, because the example suites must pass.
- CHANGELOG records both compatibility notes: a custom matcher with the same name as a new built-in now throws, and the 3.0.0 line that lists `isUrl` as shipped is corrected.
- Docs and skills are updated in the same change: `doc/matchers-and-patterns.md`, the DSL section of CLAUDE.md, and the skills references that list the built-in matchers or say "no `contains`, `in` or `startsWith`".
- Defer rather than compromise if: the claiming rule can't be reconciled with subset and ignore.

## Open Questions

- [ ] What is the exact YAML spelling of an assert entry (operators as sibling keys of `path`, or nested under an `operators` key; the operand form of `exists`; the spelling of `each`)? Non-blocking: the scenarios are written in terms of path, operator and operand, and the spelling is fixed at the design checkpoint and recorded in the context doc.
- [x] How do operators treat types and case? Decision: `eq` and `ne` compare JSON type and value, string operators are ordinal and case-sensitive, and numeric operators fail with the actual type named when applied to a non-number. Reason: the roadmap lists operator names only, and these are the readings that make each acceptance criterion checkable.
- [x] What does `each` do over zero selected values? Decision: it passes; `count` or `exists` expresses "at least one". Reason: it matches the rule the GraphQL wildcard already follows, where a wildcard over an empty array has no effect.
- [x] What counts as `isUrl`? Decision: an absolute URL with an `http` or `https` scheme. Reason: the roadmap names the matcher without a definition, and web URLs are the case test authors need.
- [x] How do the new parameterised matchers take their arguments? Decision: in the style of the existing ones, `contains(x)`, `startsWith(x)` and `oneOf(a,b,c)`, like `greaterThan(0)`. Reason: consistency with the 11 built-ins.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 7 (ASSERT-008); response document in section 3.3
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 3 (relaxed matching and richer assertions)
- Depends on: [ASSERT-007 Subset Matching and Unordered Arrays](assert-007-subset-matching-array-order.md); also FIX-003 (no spec file) through ASSERT-007
- Builds on (shipped): [ASSERT-001 Semantic Matcher Library](semantic-matcher-library.md) — the registry the new built-ins join; [FLOW-001 Variable Extraction + Injection](extraction-and-injection.md) — JSONPath and `{{variable}}` injection
- Related: [ASSERT-006 Response Header Assertions](assert-006-response-header-assertions.md) — header equality, absence, pattern and semantic checks; [ASSERT-009 Non-JSON Response Bodies](assert-009-non-json-response-bodies.md) — adds `$.bodyText`
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
