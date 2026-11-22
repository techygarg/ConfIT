---
feature: Call Verification and Response Sequencing
epic: Reduce Team Friction
status: approved
priority: P2
depends_on: [FIX-003]
personas: [component-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [MOCK-001] Call Verification and Response Sequencing

## Problem Statement

A component test asserts only what the service returns to its caller. It cannot assert that the service actually called its dependencies, how many times, or with what body and headers. A stub always answers the same way, so a test cannot exercise the service's retry or fallback logic, for example a dependency that fails once and then succeeds. And a call that matches no stub is answered with an empty 404 that the service may handle quietly, so a test can pass with every mock missing, as `doc/mock-interactions.md` itself warns. The result is component tests that confirm the response but not the behaviour behind it.

## User / Personas

**component-test-author** — a developer who writes component tests while building a service that calls other services. Wants to prove that the service made the calls it should, no more and no fewer, and that it copes when a dependency fails before it succeeds.

## Scope

**In scope:**
- `verify` on a mock interaction: asserts how many times the service called that stub, as an exact number, as zero ("never called"), or as a minimum and maximum range, optionally counting only calls with a given body or headers
- `responses` on a mock interaction, in place of `response`: an ordered list served in call order, with the last entry repeating once the list is used up
- `mock.strict`: when true, any outbound request that matches no stub fails the test, and the failure names the closest stub (the registered stub that came nearest to matching that request)
- Verification runs once, after the last attempt when a test retries, and joins the single failure list with status, body and header failures
- `bodyFromFile`, `override` and `{{variable}}` injection work on each entry of `responses` exactly as they do on `response`
- Call counts and sequence positions start fresh for every test, as the mock server's state already does
- The example service's dependency provider retries once on a 5xx response, so the examples can prove a 500-then-200 sequence

**Out of scope:**
- Delays, faults and non-JSON stub responses (MOCK-002).
- Sharing stubs between tests through default stubs, includes or fragments (Gap 9, no roadmap item). Reuse stays with YAML anchors within a file.
- Checking the order of calls across different stubs, or stateful scenarios that span several interactions.
- Integration suites. They run against real services, with no mocks by design.
- Recording real traffic and replaying it as stubs (DSL-003).

## Boundary Conditions

- `verify` counts only the calls received during the test, because the mock server resets before every test.
- A stub with no `verify` is never checked for call count. `mock.strict` does not make an uncalled stub fail; `verify` with a count does.
- When `verify` carries a body or headers, the count is of calls that matched the stub and also match those constraints. Calls that do not match them are not counted.
- A call "matches no stub" when no registered stub accepts it, including a call that matches a stub's path but not its method, query, headers or body.
- An interaction with both `response` and `responses` is a definition error.
- With `responses`, call n receives entry n, and every call beyond the end of the list receives the last entry. Two interactions with sequences advance independently.
- `mock.strict` applies only to tests that have a `mock:` block. A test with no `mock:` block keeps today's behaviour, where an unmatched call gets a 404 and nothing fails, so the "discover what a service calls" workflow in `doc/mock-interactions.md` still works.
- When a test retries (FLOW-006), calls from every attempt are counted, and verification is evaluated once after the final attempt.

## Assumptions

- FIX-003 is in place, so verification failures can join the single failure list.
- WireMock.Net 2.8.0, the engine the library already ships with, records requests, supports stateful scenarios and reports the closest stub for an unmatched request, so this feature exposes existing engine capability.
- Calls made one after another from the service reach a sequenced stub in a deterministic order. Concurrent calls to the same sequenced stub take entries in arrival order.
- FLOW-006 is built before this feature in roadmap order but is not a dependency. Where it is not delivered, a test makes one attempt and the retry criterion in Scenario 4 does not apply.
- The out-of-process proof is the AppLauncher suite (the example service as a real process, plus WireMock). The integration suite has no mocks and must stay green after the provider change.

## Scenarios

### Scenario 1: Author verifies how often a dependency was called

A test states how many calls the service should have made to a dependency, and fails when the count is wrong.

**Acceptance Criteria:**
- Given one interaction with `verify` count `1` and another with a range of minimum `1` and maximum `3`, when the service calls the first stub once and the second twice, then the test passes
- Given an interaction with `verify` count `2` and a service that calls the stub once, when the test completes, then it fails and the failure names the stub by method and path, with expected `2` and actual `1`
- Given an interaction with `verify` count `0` and a service that never calls the stub, when the test completes, then the test passes
- Given an interaction with `verify` count `0` and a service that calls the stub once, when the test completes, then the test fails with actual `1`
- Given an interaction with a range of minimum `1` and maximum `3` and a service that calls the stub 4 times, when the test completes, then the test fails and the failure states the range and actual `4`
- Given an interaction with `verify` count `2` restricted to requests with the body `{ email: a@b.c }` and a service that calls the stub twice, once with that body, when the test completes, then the test fails with expected `2` matching calls and actual `1`

### Scenario 2: Author serves different responses on consecutive calls

A dependency that fails first and then succeeds exercises the service's retry or fallback logic.

**Acceptance Criteria:**
- Given an interaction whose `responses` list is a 500 followed by a 200 with a body, when the service calls the stub twice, then the first call receives the 500 and the second receives the 200 and its body
- Given the same stub and a third call, when the service makes it, then it receives the 200 again
- Given two interactions that each have their own `responses` list, when the service calls both repeatedly, then each list advances independently of the other
- Given an interaction that has both `response` and `responses`, when the test runs, then it fails with a definition error that names the interaction, before any request is sent
- Given a `{{variable}}` and a `bodyFromFile` inside entries of `responses`, when the test runs, then each entry is loaded and injected as `response` would be
- Given a service that retries its dependency call once on a 5xx, a stub with `responses` of 500 then 200, and `verify` count `2`, when the API is called, then the service returns its normal success response and the verification passes

### Scenario 3: Unmatched outbound calls fail the test in strict mode

A call the test did not declare is an error, not a silent 404.

**Acceptance Criteria:**
- Given `mock.strict: true` and a service that calls `GET /api/other` which no stub matches, when the test completes, then it fails and the failure lists the unmatched request's method, path and query and names the closest stub
- Given `mock.strict: true` and a service whose every call matches a stub, when the test completes, then the test passes
- Given `mock.strict: true`, an unmatched call and an expected status code that differs from the actual one, when the test completes, then one failure lists both problems
- Given a test with no `mock:` block and a service that makes an unmatched call, when the test completes, then the call gets a 404 as today and nothing fails
- Given `mock.strict` omitted or false and a service that makes an unmatched call, when the test completes, then the behaviour is the same as today
- Given `mock.strict: true` and three interactions that each carry `verify` count `1`, when the service calls each once, then the test passes

### Scenario 4: Mock failures are reported once, after the last attempt

Mock checks are part of the one verdict on a test, not a separate failure.

**Acceptance Criteria:**
- Given a call-count mismatch and a response body mismatch in the same test, when the test completes, then one failure lists both
- Given a test with `retry` of 3 attempts (FLOW-006) and a stub with `verify` count `3` that each attempt calls once, when the test finishes, then the verification is evaluated once, after the final attempt, and passes
- Given a stub with `responses` used by one test and the same stub definition used by the next test, when the next test runs, then its sequence starts again from the first entry and its call count starts at zero

## Implementation Notes

1. Call verification — exact, zero and range counts, with optional body and header constraints, evaluated after the API call.
2. Sequenced responses — an ordered `responses` list with the last entry repeating, independent per interaction.
3. Strict mode — unmatched outbound requests fail the test and name the closest stub.
4. One verdict — mock failures join the single failure list, after the final attempt, with state reset per test.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged. `HttpMockServer` keeps its public constructor, `Initialize` and `Dispose`, and the mock state still resets before every test.
- `ResultMatcher.MatchResponseBody` and `MatchResult` keep their current public shape. Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API (overloads only).
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency; the engine is WireMock.Net 2.8.0.
- `verify`, `responses` and `mock.strict` are optional. A test file that does not use them behaves exactly as it does today.
- Everywhere an interaction's `response` is read today (registration with the mock server, resolution of `bodyFromFile` and `override`, and `{{variable}}` injection) must also handle each entry of `responses`.
- Example coverage: new numbered, block-style YAML cases in `example/User.ComponentTests/TestCase/` and in `example/User.ComponentTests.AppLauncher/TestCase/`, each registered in its csproj: the provider gets a 500 then a 200 and the test verifies 2 calls, and a strict-mode test verifies each of the three dependency calls once. The integration suite has no mocks by design, so no new integration cases apply, but it must stay green after the example provider change. No JSON, no new example test class, no existing expectation edited.
- Negative paths (count mismatch, range mismatch, strict-mode failure) are proven in unit tests against a real WireMock server and in the pipeline harness, not in the example suites, because the example suites must pass.
- `tools/check-testcases.py` accepts `responses` in place of `response`, plus `verify` and `mock.strict`, in component suites, still rejects `mock:` blocks in integration suites, and reports 0 errors on all three example suites.
- Docs and skills are updated in the same change: `doc/mock-interactions.md`, `doc/test-file-format.md`, the DSL section of CLAUDE.md, and the skills references that say stubs are static or that outbound calls cannot be verified.
- Defer rather than compromise if: WireMock 2.8 scenarios turn out not to be deterministic.

## Open Questions

- [ ] What is the exact YAML spelling of `verify` (the count, the minimum and maximum, and the body and header restrictions)? Non-blocking: the scenarios use `count`, `min` and `max` as proposals, the spelling changes no scope or behaviour, and it is fixed at the design checkpoint and recorded in the context doc.
- [x] What is counted when `verify` carries a body or headers? Decision: calls that matched the stub and also match those constraints. Reason: it lets one stub answer many calls while a test still asserts how many carried a specific body.
- [x] What happens when `response` and `responses` are both present? Decision: a definition error naming the interaction. Reason: a silently ignored field is the inert-field defect the repository's operational learnings warn against.
- [x] Does `mock.strict` fail a stub that was never called? Decision: no; `verify` with a count requires calls. Reason: strict mode covers calls the test did not declare, and requiring calls is what `verify` is for.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 13 (MOCK-001); mock proof strategy in section 3.5
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 7 (verify outbound calls) and Gap 8 (sequenced responses, delays, faults)
- Depends on (no spec file): FIX-003 Drop FluentAssertions 8; report every failure
- Builds on (shipped): [Mock Interactions](../../../doc/mock-interactions.md) — the stub model, reset-per-test and unmatched-call behaviour this feature extends
- Related: [FLOW-006 Retry, Poll-Until, Delay and Timeout](flow-006-retry-poll-delay-timeout.md) — verification runs after the final attempt; [MOCK-002 Delays, Faults and Non-JSON Stubs](mock-002-delays-faults-non-json-stubs.md) — builds on `responses`
- Epic index: [reduce-team-friction.md](../epics/reduce-team-friction.md)
