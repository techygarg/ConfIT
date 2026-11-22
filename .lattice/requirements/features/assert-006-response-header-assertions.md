---
feature: Response Header Assertions
epic: Remove the Capability Ceiling
status: approved
priority: P1
depends_on: [FIX-003]
personas: [component-test-author, integration-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [ASSERT-006] Response Header Assertions

## Problem Statement

`api.response.headers` is accepted by the test DSL, variable-injected, and listed as supported in `doc/test-file-format.md`, but nothing compares it: `BaseTest.Verify` checks the status code and the body only. A test that declares `headers: { Location: /api/user/42 }` passes whatever the service sends. A component-test author gets false confidence from a field that looks enforced, and an integration-test author cannot assert `Content-Type`, `Location`, caching or security headers at all. The same inert-field pattern is already recorded in the repository's operational learnings.

## User / Personas

**component-test-author** — a developer testing a service in-process with mocked dependencies. Writes the test while building the endpoint, and wants to assert what the controller actually returns, such as a `201` with a `Location` header.

**integration-test-author** — a QA engineer testing a deployed service as a black box. Headers (content type, location, caching, security) are part of the contract being validated, and the author has no access to the service source to check them another way.

## Scope

**In scope:**
- Every header listed in `api.response.headers` is compared with the actual response: names are case-insensitive, content headers such as `Content-Type` are included, and expected values are variable-injected before comparison
- A header with several values is compared as its raw values joined with `", "`, in the order received
- `Content-Type` is compared by media type when the expected value carries no parameters
- A null expectation (`~` in YAML, `null` in JSON) asserts that the header is absent
- `matcher.headers.pattern` (regular expression) and `matcher.headers.semantic` (named matchers) validate header values, reusing the existing regex handling and the existing semantic-matcher registry, including consumer-registered custom matchers
- Header failures join the single failure list introduced by FIX-003, so one failing test reports its status, body and header problems together
- `extract` of `$.headers.*` keeps its current meaning (names lower-cased, first value)
- A CHANGELOG entry states that response headers are now enforced

**Out of scope:**
- Operator assertions on headers (`startsWith`, `contains`, `in`, ...). Those belong to ASSERT-008's `matcher.assert` over `$.headers`; this feature adds equality, absence, pattern and semantic checks only.
- Asserting the headers the service under test sent to a mocked dependency (MOCK-001 `verify`).
- Cookie parsing and `Set-Cookie` attribute assertions.
- Case-insensitive value comparison, or reordering of multi-valued headers. Values are compared exactly as received.
- Response-time assertions (ASSERT-005).

## Boundary Conditions

- A test with no `api.response.headers` and no `matcher.headers` performs no header check. Its behaviour is identical to today.
- Headers a framework adds on its own (`Date`, `Server`, `Content-Length`, ...) are compared only when the test lists them.
- Name matching is case-insensitive on both the expected and the actual side, for response headers and content headers alike.
- A header named under `matcher.headers.pattern` or `matcher.headers.semantic` is validated by that rule alone, even when it is also listed under `headers:`.
- A pattern or semantic rule for a header the response does not carry is a failure that names the header as missing.
- A `Content-Type` expectation that includes parameters (for example `application/json; charset=utf-8`) must match the full value.
- `extract` and equality checks read headers differently on purpose: `extract` returns the first value under a lower-cased name; equality compares all values joined.

## Assumptions

- FIX-003 is in place: a single failure list exists for status, body, semantic and pattern failures, and matching no longer mutates its inputs.
- A null header value written as `~` (YAML) or `null` (JSON) reaches the matcher as null.
- In the scenarios below, the response's status code and body match the test's expectation unless a criterion says otherwise, so header checks alone decide the outcome.
- No example test case in the repository lists `api.response.headers` today (checked when this spec was written), so enforcing headers changes no existing example outcome.
- Suites outside this repository that list headers they never verified will start failing. The roadmap accepts this as a deliberate change and calls it out in the CHANGELOG.

## Scenarios

### Scenario 1: Author compares the listed response headers

A test lists the headers it expects, and the response is checked against them name by name.

**Acceptance Criteria:**
- Given a response carrying `Location: /api/user/42` and an expectation `headers: { Location: /api/user/42 }`, when the response is verified, then the test passes
- Given the same response and an expectation that names the header `location` in lower case, when the response is verified, then the test passes
- Given a response whose `Content-Type` is carried as a content header and an expectation naming `Content-Type`, when the response is verified, then the header is found and compared like any other response header
- Given a response header with the two values `a` and `b` and an expectation `a, b`, when the response is verified, then the test passes
- Given an earlier test extracted `userId` as `42` and the expectation `Location: /api/user/{{userId}}`, when the response carries `Location: /api/user/42`, then the test passes

### Scenario 2: Author asserts content type and absent headers

Two common contract checks: the media type of the body, and the absence of a header the service should not leak.

**Acceptance Criteria:**
- Given an expectation `Content-Type: application/json` and a response with `Content-Type: application/json; charset=utf-8`, when the response is verified, then the test passes
- Given an expectation `Content-Type: application/json; charset=utf-8` and a response with `Content-Type: application/json; charset=utf-16`, when the response is verified, then the test fails and the failure shows both values
- Given an expectation `Content-Type: text/plain` and a response with `Content-Type: application/json`, when the response is verified, then the test fails and the failure shows the expected and the actual media type
- Given an expectation `X-Powered-By: ~` and a response that has no `X-Powered-By` header, when the response is verified, then the test passes
- Given the same expectation and a response carrying `X-Powered-By: ASP.NET`, when the response is verified, then the test fails and the failure names the header and its actual value

### Scenario 3: Author validates a header value by pattern or named matcher

A header value that is generated by the service (a location, a request id) is validated by shape instead of by exact value.

**Acceptance Criteria:**
- Given `matcher.headers.pattern: { Location: '^/api/user/\d+$' }` and a response with `Location: /api/user/42`, when the response is verified, then the test passes
- Given the same rule and a response with `Location: /api/other`, when the response is verified, then the test fails and the failure names the header, the pattern and the actual value
- Given `matcher.headers.semantic: { X-Request-Id: isUuid }` and a response whose `X-Request-Id` is a UUID, when the response is verified, then the test passes
- Given the same rule and a response whose `X-Request-Id` is `not-a-uuid`, when the response is verified, then the test fails and the failure names the header and the matcher
- Given a custom matcher registered in `SuiteConfig.CustomMatchers` and named under `matcher.headers.semantic`, when the response is verified, then that matcher is applied to the header value
- Given a header listed under `headers:` with an exact value and also under `matcher.headers.pattern`, when the response is verified, then only the pattern rule is applied to that header

### Scenario 4: Header mismatch is reported with the other failures

A wrong or missing header fails the test and is reported in the same failure as any other mismatch, so the author fixes everything in one run.

**Acceptance Criteria:**
- Given a response where the status code, one body field and one header all differ from the expectation, when the response is verified, then one failure is raised that lists all three problems
- Given an expected header that the response does not carry, when the response is verified, then the failure names the header, the expected value and that the header was not present
- Given a pattern or semantic rule for a header the response does not carry, when the response is verified, then the test fails and the failure names the header as missing
- Given only a header differs and the status and body match, when the response is verified, then the test fails and only the header problem is listed

### Scenario 5: Existing tests and extraction are unaffected

Adding enforcement must not change tests that never listed headers, and must not change what `extract` returns.

**Acceptance Criteria:**
- Given a test with no `api.response.headers` and no `matcher.headers`, when it runs, then its outcome is identical to the outcome before this feature
- Given `extract: { location: $.headers.location }` on a create response that carries `Location`, when the test passes, then the variable holds the header's first value, as before this feature
- Given a later test whose request is `GET {{location}}`, when it runs against the example service, then the request returns 200, showing that the asserted header points at a real resource

## Implementation Notes

1. Exact header comparison — names, values, content headers, variable injection and absence.
2. Content-type rule — compare the media type unless the expectation carries parameters.
3. Pattern and semantic header rules — reuse the existing regex handling and semantic-matcher registry.
4. Failure reporting and compatibility — header failures in the single failure list, CHANGELOG entry for the enforcement change.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged.
- `ResultMatcher.MatchResponseBody` and `MatchResult` keep their current public shape. Additions are overloads or init-only members only.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API; any addition is an overload, never an optional parameter.
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency.
- `matcher.headers.pattern` and `matcher.headers.semantic` are new optional keys. `api.response.headers` already exists and becoming enforced is a deliberate behaviour change for files that list it; it is recorded in the CHANGELOG as a Changed entry with a compatibility note.
- Header rules reuse the one regex handling and the one semantic-matcher registry (built-in plus `SuiteConfig.CustomMatchers`). There is no second, header-only registry. Built-in matcher names stay declared in `src/ConfIT/`, where `tools/check-testcases.py` reads them.
- `extract` keeps its documented header semantics (names lower-cased, first value).
- Example coverage: new numbered, block-style YAML cases in both `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/` for media type, a `Location` pattern, `X-Powered-By` absent, and extract-then-GET; each registered in its csproj. No JSON, no new example test class, no existing expectation edited. The cases must not rely on headers only Kestrel sends (such as `Server`), because component tests run on the in-process test server.
- The example service's `POST /api/user` returns a created result carrying `Location` (an additive example-service change planned in the roadmap).
- Negative paths (a wrong or missing header being reported) are proven in the unit-test pipeline harness, not in the example suites, because the example suites must pass.
- `tools/check-testcases.py` reports 0 errors on all three example suites and understands `matcher.headers`.
- Docs and skills are updated in the same change: the `headers` rows in `doc/test-file-format.md`, `doc/matchers-and-patterns.md`, `doc/failure-output.md`, and any skills reference that says headers are not asserted.
- Defer rather than compromise if: the header DSL would collide with ASSERT-008's.

## Open Questions

- [x] Where does the header matcher DSL sit relative to ASSERT-008's assertions? Decision: `matcher.headers.pattern` and `matcher.headers.semantic` live here, and operator assertions over headers are ASSERT-008's `matcher.assert` on `$.headers`. Reason: one place per kind of check avoids the collision the roadmap names as this feature's defer trigger.
- [x] What happens when a header is listed both with an exact value and under a pattern or semantic rule? Decision: the rule validates it and the exact comparison is skipped for that header. Reason: it mirrors how a body field claimed by `pattern` or `semantic` is excluded from the exact comparison.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 5 (ASSERT-006); response document in section 3.3
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 2 (response header assertions) and the "Fix first" row on `api.response.headers`
- Depends on (no spec file): FIX-003 Drop FluentAssertions 8; report every failure
- Builds on (shipped): [FLOW-001 Variable Extraction + Injection](extraction-and-injection.md) — the `$.headers.*` paths and header semantics of `extract`; [ASSERT-001 Semantic Matcher Library](semantic-matcher-library.md) — the registry reused here
- Related: [ASSERT-008 Assertion Expressions and More Matchers](assert-008-assertion-expressions.md) — operator assertions over headers
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
