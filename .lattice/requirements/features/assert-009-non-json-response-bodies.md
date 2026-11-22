---
feature: Non-JSON Response Bodies
epic: Remove the Capability Ceiling
status: approved
priority: P1
depends_on: [FIX-002, ASSERT-008]
personas: [integration-test-author, component-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [ASSERT-009] Non-JSON Response Bodies

## Problem Statement

ConfIT treats every response body as JSON. Once FIX-002 is in, an empty body is handled and a non-JSON body produces a readable failure, but such a body still cannot be asserted: a health endpoint that returns the text `OK`, a service that answers in XML, or a `text/plain` error message has no way to be checked. A response labelled `application/json` that carries something else, typically a proxy's HTML error page, fails with a parser message instead of a test failure that says what came back. Integration-test authors meet this on every legacy or infrastructure endpoint in a deployed environment.

## User / Personas

**integration-test-author** — a QA engineer testing a deployed environment as a black box. Besides JSON APIs, the environment has health checks, legacy XML services and plain-text error pages that are part of what needs checking.

**component-test-author** — a developer whose service answers some endpoints with text or XML, and who wants those endpoints covered by the same declarative tests as the JSON ones.

## Scope

**In scope:**
- The body kind is chosen from the response `Content-Type`: JSON (`application/json` and any `+json` type), XML (`application/xml`, `text/xml` and any `+xml` type) and text (any other `text/*` type)
- When `Content-Type` is missing or is none of those, the body is treated as JSON if it parses as JSON and as text otherwise, so suites that pass today keep passing
- A text body is exposed at `$.body` as a string; an XML body is converted to JSON at `$.body`; the raw response text is available at `$.bodyText` for every kind
- `api.response.bodyText` is an exact match against the raw response text, after variable injection
- Contains and regular-expression checks on the raw text use ASSERT-008's `matcher.assert` on `$.bodyText`, not a second set of text matchers
- `extract` can read `$.body` and `$.bodyText`
- A response whose JSON content type carries invalid JSON, or whose XML content type carries malformed XML, fails with a verification failure that names the content type and shows the start of the body, instead of a parser exception
- `SaveApiResponse` writes `.txt` for text and `.xml` for XML (and `.json` as today) without changing its signature
- `ITestProcessor.After`, `BaseTest.Log` and `Verify` keep receiving a JSON token: a string token for text, the converted object for XML
- Static text and XML endpoints on the example service so both example suites can prove the behaviour

**Out of scope:**
- XPath assertions. Converted JSON plus `$.bodyText` is the chosen design; XPath is raised only if the defer trigger below fires.
- Binary bodies (images, files, archives), multipart responses and streamed responses (INT-003).
- Non-JSON request bodies (XML, form, multipart or text requests).
- XML Schema (XSD) validation, namespace-aware XML matching, SOAP envelope helpers and HTML parsing.
- Hash or byte-level assertions on a body.

## Boundary Conditions

- Content-type detection ignores media-type parameters such as `charset`, and ignores case.
- An empty body keeps FIX-002's behaviour whatever the `Content-Type`.
- For a text or XML response, an omitted `body` means `$.body` is not compared exactly; the check is whatever `bodyText` or `matcher.assert` states. For a JSON response, an omitted `body` keeps the meaning FIX-002 gives it, "expect an empty body".
- `bodyText` is an exact comparison of the raw text: whitespace and line endings count. Authors who need tolerance use `matcher.assert` operators on `$.bodyText`.
- `body` and `bodyText` may both be given. Each is checked, and both failures are reported.
- The XML conversion follows one documented rule. A repeated element becomes an array and a single element becomes an object, so a `body:` expectation written for one element does not match a response with two. The rule is documented with examples in `doc/`.
- A `body:` JSON expectation against a text response fails with a message that says a JSON body was expected and the response was text, instead of a field-level diff against a string.

## Assumptions

- FIX-002's response-body reading is in place (an empty body is JSON null, a non-JSON body is a readable failure).
- ASSERT-008's `matcher.assert` exists, so `$.bodyText` can be checked for contains and matches.
- Services under test label their content correctly. A mislabelled response gets a clear failure rather than a guess, except where `Content-Type` is missing.
- The XML a test needs to assert is well-formed and does not depend on namespace prefixes.

## Scenarios

### Scenario 1: Author asserts a text response

A health endpoint returns the text `OK`, and the test checks it.

**Acceptance Criteria:**
- Given a response with `Content-Type: text/plain` and body `OK`, and an expectation `bodyText: OK`, when the response is verified, then the test passes
- Given the same response and an expectation `body: OK`, when the response is verified, then the test passes, because a text body is exposed at `$.body` as a string
- Given the same response and an expectation `bodyText: ok`, when the response is verified, then the test fails and the failure shows the expected and the actual text
- Given the same response and an assert entry on `$.bodyText` with `contains` `OK`, when the response is verified, then the test passes
- Given the same response and `extract: { msg: $.body }`, when the test passes, then the variable `msg` holds `OK`

### Scenario 2: Author asserts an XML response

A legacy service answers in XML, and the test checks values inside it and, when needed, the exact text.

**Acceptance Criteria:**
- Given a response with `Content-Type: application/xml` and body `<user><id>7</id><name>Alice</name></user>` and an assert entry on `$.body.user.name` with `eq` `Alice`, when the response is verified, then the test passes
- Given the same response and an expectation `bodyText` equal to the raw XML string, when the response is verified, then the test passes
- Given the same response and an expectation `bodyText` equal to the same XML with different whitespace between elements, when the response is verified, then the test fails, because `bodyText` is an exact match
- Given responses with `Content-Type: text/xml` and `Content-Type: application/soap+xml`, when each is read, then both are treated as XML
- Given one response whose root contains a single `<item>` and another whose root contains two `<item>` elements, when each is converted, then the single element becomes an object and the two elements become an array of two objects, as the documented rule states

### Scenario 3: Mislabelled or malformed content fails with a clear message

A response whose content does not match its label, or a JSON expectation against a text response, is reported as a test failure that says what arrived.

**Acceptance Criteria:**
- Given a response with `Content-Type: application/json` and the body `<html>Bad Gateway</html>`, when the response is verified, then the test fails with a verification failure that names the content type and shows the start of the body, and no JSON parser exception reaches the test runner
- Given a response with `Content-Type: application/xml` and malformed XML, when the response is verified, then the test fails with a verification failure that names the content type and shows the start of the body
- Given a response with `Content-Type: text/plain` and body `OK` and an expectation `body: { ok: true }`, when the response is verified, then the test fails with a message that says a JSON body was expected and the response was text, not a field-level diff
- Given the same text response, an expectation `body: { ok: true }` and an expected status code that differs from the actual one, when the response is verified, then one failure lists both the status problem and the body-kind problem

### Scenario 4: Saved responses and processors keep working

Persisting and processing responses must not break for the new body kinds.

**Acceptance Criteria:**
- Given `ApiResponseFolder` is configured and the response is the text `OK`, when the test passes, then a file named after the test with the extension `.txt` is written containing `OK`
- Given the same configuration and an XML response, when the test passes, then a file with the extension `.xml` is written containing the raw XML
- Given the same configuration and a JSON response, when the test passes, then the file is written with the extension `.json`, as before
- Given a registered `ITestProcessor`, when a test receives a text response and then an XML response, then `After` receives a string token for the text response and the converted object for the XML response
- Given a consumer subclass that overrides `SaveApiResponse` with its current signature, when the subclass is compiled against the new version, then it compiles unchanged

### Scenario 5: JSON suites are unaffected

Existing JSON tests, including those against services with sloppy content types, behave as they do today.

**Acceptance Criteria:**
- Given a response with `Content-Type: application/json; charset=utf-8` and valid JSON, when the response is verified, then the outcome is identical to the outcome before this feature
- Given a response with `Content-Type: application/problem+json` and valid JSON, when the response is verified, then the body is treated as JSON
- Given a response with no `Content-Type` and the body `{"id": 1}`, when the response is verified, then the body is treated as JSON
- Given a response with no `Content-Type` and the body `OK`, when the response is verified, then the body is treated as text and no parser exception is raised
- Given an empty body with any `Content-Type`, when the response is verified, then the behaviour defined by FIX-002 applies

## Implementation Notes

1. Body kind from content type, with the JSON-then-text fallback that keeps existing suites passing.
2. Text bodies — `$.body`, the exact `bodyText` match and assertions over `$.bodyText`.
3. XML bodies — converted JSON plus raw text, with the documented single-versus-repeated element rule.
4. Clear failures for mislabelled content, and `.txt` and `.xml` response files.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse` (a protected virtual taking `string apiResponseFolder, string testName, JToken response`). `ITestProcessor.After` and `BaseTest.Log` keep their JSON-token shapes.
- `ResultMatcher.MatchResponseBody` and `MatchResult` keep their current public shape. Additions are overloads or init-only members only.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API (overloads only).
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency: XML conversion uses what the library already references.
- `api.response.bodyText` is a new optional key. A test file that does not use it behaves exactly as it does today.
- Example coverage: new numbered, block-style YAML cases in both `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/` against new static text and XML endpoints on the example service (an additive change); each registered in its csproj. No JSON, no new example test class, no existing expectation edited.
- Negative paths (a JSON expectation against a text response, malformed content) are proven in the unit-test pipeline harness, not in the example suites, because the example suites must pass.
- `tools/check-testcases.py` reports 0 errors on all three example suites and no longer reports a missing expected `body` when `bodyText` is given.
- CHANGELOG records the compatibility note: the body kind now follows `Content-Type`, so a JSON body served with a `text/*` type is treated as text.
- Docs and skills are updated in the same change: `doc/test-file-format.md` (`bodyText`), `doc/matchers-and-patterns.md` (`$.bodyText`), the XML conversion rule with examples, and the skills references that say response bodies must be JSON.
- Defer rather than compromise if: XML's single-element-versus-array ambiguity makes `body:` untrustworthy. Then ship text plus XML-as-text, and ask "XPath or converted JSON?".

## Open Questions

- [x] How is a body kind chosen when `Content-Type` is missing or unrecognised? Decision: the body is treated as JSON if it parses and as text otherwise. Reason: it preserves today's behaviour for services that omit the header, so no existing suite changes outcome.
- [x] Is `$.bodyText` available for JSON bodies too? Decision: yes, for every body kind. Reason: one path works for every response, which keeps `matcher.assert` and `extract` uniform.
- [x] What does an omitted `body` mean for a text or XML response? Decision: `$.body` is not compared exactly, and the check is whatever `bodyText` or `matcher.assert` states; JSON keeps FIX-002's "expect an empty body". Reason: the raw text is the subject of a text or XML test, and "expect empty" would contradict a response that has content.
- [ ] Should XML be asserted with XPath instead of converted JSON? Non-blocking: converted JSON is the approved design; the question is asked only if the defer trigger above fires.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 8 (ASSERT-009); response handling in section 3.2
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 1 (empty and non-JSON responses)
- Depends on: [ASSERT-008 Assertion Expressions and More Matchers](assert-008-assertion-expressions.md); FIX-002 Empty and bodyless responses (no spec file)
- Builds on (shipped): [FLOW-001 Variable Extraction + Injection](extraction-and-injection.md) — `extract` paths over the response document
- Related: [MOCK-002 Delays, Faults and Non-JSON Stubs](mock-002-delays-faults-non-json-stubs.md) — the mock-side counterpart that serves text and XML
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
