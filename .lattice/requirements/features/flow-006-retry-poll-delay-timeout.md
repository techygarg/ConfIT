---
feature: Retry, Poll-Until, Delay and Timeout
epic: Remove the Capability Ceiling
status: approved
priority: P1
depends_on: [FIX-003, ASSERT-008]
personas: [integration-test-author, component-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [FLOW-006] Retry, Poll-Until, Delay and Timeout

## Problem Statement

ConfIT sends each request once and judges the first response. A service whose state settles after the call returns (an asynchronous job, a replica that lags the write, a queue consumer) cannot be tested reliably: the first read sees `pending` and the test fails, or the author adds a fixed sleep in C#. The repository's skills documentation lists eventual consistency as having no honest workaround. There is also no way to pause before or after a request and no per-request timeout, so a hung endpoint holds the test until the HTTP client's default of 100 seconds expires.

## User / Personas

**integration-test-author** — a QA engineer testing asynchronous flows in a deployed environment, where "done" arrives some time after the request that started the work.

**component-test-author** — a developer who wants to exercise how the service behaves when a call is slow or fails the first time, and who needs a test to give up quickly instead of waiting out the default timeout.

## Scope

**In scope:**
- `api.retry` with `attempts` and `intervalMs`: the request is re-sent and re-verified until the test's own verification passes or the attempts are used up; the final failure reports the attempt count. `attempts` is the total number of sends, so `1` means no retry
- Verification failures, transport errors and timeouts are retried. Definition errors and variable errors are not
- Variable injection, mock registration and `vars` happen once, before the first attempt; `extract` and the saved response happen once, from the passing attempt
- `ITestProcessor.Before` is called once, before the first attempt; `After` is called once, with the final attempt's response
- `delayBeforeMs` and `delayAfterMs` on `api` pause before the first attempt and after the test finishes
- `api.request.timeoutMs` sets a per-attempt timeout, and a value above the HTTP client's own timeout is rejected
- A retried test is reported as one row: passed if any attempt passed, failed otherwise
- Invalid values for any of these keys are rejected with an error that names the key

**Out of scope:**
- A separate `until` condition. The condition to poll on is the test's own verification: a body expectation, a matcher, or an ASSERT-008 assertion.
- Backoff or jitter between attempts, suite-wide default retry settings, retrying only on chosen status codes, and honouring `Retry-After`.
- One result row per attempt, or per-attempt reporting beyond the attempt count on the final failure.
- Retrying calls the service under test makes to its own dependencies. That is the service's logic and is exercised through MOCK-001's sequenced responses.
- Waiting for the service to become ready at suite start (the AppLauncher's readiness probes).
- A timeout that covers a whole test, and parallel execution.

## Boundary Conditions

- A test without `retry` is sent once and behaves exactly as today, including the order of `Before`, the request, `After` and verification. `attempts: 1` is the same.
- `intervalMs: 0` means attempts follow each other with no wait.
- `delayBeforeMs` applies once before the first attempt, not before each retry. `delayAfterMs` applies once after the final attempt, whether the test passed or failed.
- `timeoutMs` applies to each attempt on its own. A timed-out attempt counts as an attempt and is retried while attempts remain.
- Mock stubs are registered once and persist across attempts, so a sequenced stub (MOCK-001 `responses`) advances from one attempt to the next. Mock-side verification, when present, is evaluated once after the final attempt.
- With `retry`, `After` receives the final attempt's response and is called before that attempt's verification outcome is raised, which keeps today's order of `After` before `Verify`.
- Failure diagnostics (ASSERT-010) describe the final attempt.
- Tests that `depends:` on a retried test see only its final result.
- ConfIT does not cap the total time of a retried test. It is at most `attempts` times (timeout plus interval), and authors choose the numbers.

## Assumptions

- FIX-003 is in place, so matching does not mutate the expected body and re-verifying it on every attempt is safe.
- ASSERT-008 is in place, so "poll until a field has a value" can be written as an assertion as well as a body expectation.
- The example service's jobs endpoint reports `done` on the third read, counted rather than timed, so the example tests are deterministic. Example intervals are 200 ms or less.
- The consumer's `HttpClient` timeout, 100 seconds unless the consumer changes it, is the upper limit for a per-request timeout.

## Scenarios

### Scenario 1: Test polls until the response settles

A job endpoint reports `pending` twice and `done` on the third read, and the test waits for it.

**Acceptance Criteria:**
- Given `retry: { attempts: 5, intervalMs: 100 }`, an endpoint that reports `status: pending` on its first two reads and `status: done` on the third, and an expectation of `status: done`, when the test runs, then the request is sent exactly 3 times and the test passes
- Given the same test, when the suite summary is read, then the test appears as a single passed row
- Given the same test with an `extract` block, when the test passes, then `extract` ran once, with the values of the third response
- Given an `ITestProcessor` registered for the test, when the test passes, then `Before` was called once and `After` was called once, with the third response
- Given an `ApiResponseFolder` is configured, when the test passes, then the response file was written once, with the third response

### Scenario 2: Attempts run out

When the response never settles, the test fails after the last attempt and says how many were made.

**Acceptance Criteria:**
- Given `retry: { attempts: 3, intervalMs: 50 }` and an endpoint that never satisfies the expectation, when the test runs, then the request is sent exactly 3 times and the test fails
- Given the same failure, when the output is read, then it states that 3 attempts were made and lists the mismatches of the last attempt
- Given every attempt fails with a transport error such as a refused connection, when the test runs, then 3 attempts are made, the test fails, and the exception that reaches the test runner has its original transport exception type
- Given `attempts: 1`, when the test runs, then the request is sent once and the behaviour is identical to a test without `retry`
- Given a retried test that exhausts its attempts, when the file continues, then its `extract` block did not run and a test that `depends:` on it is skipped

### Scenario 3: Definition errors are not retried and invalid settings are rejected

A mistake in the test itself is reported at once instead of being repeated.

**Acceptance Criteria:**
- Given a retried test that uses an undefined `{{variable}}`, when it runs, then it fails once with the existing undefined-variable error and the request is never sent
- Given a retried test that names an unknown semantic matcher, when it runs, then it fails once with the existing error and the request is never sent
- Given `retry: { attempts: 0 }`, when the test runs, then it fails with an error that names `attempts` and says the minimum is 1, before any request is sent
- Given a negative `intervalMs`, `delayBeforeMs` or `delayAfterMs`, when the test runs, then it fails with an error that names the key, before any request is sent
- Given `timeoutMs` larger than the HTTP client's own timeout, when the test runs, then it fails with an error that names both values, before any request is sent

### Scenario 4: Request gives up after its own timeout

A hung endpoint ends the attempt after the author's limit, not the client's default.

**Acceptance Criteria:**
- Given `api.request.timeoutMs: 500` and an endpoint that answers after 2 seconds, when the test runs, then the attempt is abandoned, the test fails with a timeout failure that names the 500 ms limit, and the failure is reported before the 2 seconds have passed
- Given the same limit with `retry: { attempts: 2, intervalMs: 0 }` and an endpoint that answers slowly the first time and quickly the second, when the test runs, then the test passes on the second attempt
- Given `timeoutMs: 5000` and an endpoint that answers in 300 ms, when the test runs, then the test passes
- Given no `timeoutMs`, when the test runs, then the HTTP client's own timeout applies, as today

### Scenario 5: Author pauses around a request

A fixed pause gives an asynchronous system time to settle before or after a step.

**Acceptance Criteria:**
- Given `delayBeforeMs: 300`, when the test runs, then the request is sent at least 300 ms after the test started
- Given `delayAfterMs: 300` on one test that is followed by another, when the suite runs, then the next test's request is sent at least 300 ms after the first test's verification finished
- Given `delayBeforeMs: 300` together with `retry: { attempts: 3, intervalMs: 0 }`, when the test runs, then the delay is applied once, before the first attempt, and not before each retry
- Given `delayAfterMs: 300` on a test that fails, when the suite runs, then the delay still applies after the failure

## Implementation Notes

1. Retry and poll — re-send and re-verify with an interval, the attempt count on the final failure, and once-only side effects.
2. Per-request timeout — enforced per attempt, with a definition error above the client's own limit.
3. Delays — before the first attempt and after the test finishes.
4. Definition-error handling — errors that are not retried, and rejection of invalid settings.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged. `ITestProcessor` keeps its two methods and the `After(TestApi, JToken)` shape.
- `ResultMatcher.MatchResponseBody` and `MatchResult` keep their current public shape.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API: `Execute(TestApi)` still works, and cancellation and timeouts arrive as an additional overload, never as an optional parameter.
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency.
- `api.retry`, `api.delayBeforeMs`, `api.delayAfterMs` and `api.request.timeoutMs` are optional. A test file that does not use them behaves exactly as it does today.
- Example coverage: new numbered, block-style YAML cases in both `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/` against a new count-based jobs endpoint (done on the third read, so deterministic) and a slow endpoint used with `timeoutMs`; each registered in its csproj. Intervals are 200 ms or less and no example assertion depends on elapsed time. Both endpoints are additive example-service changes. No JSON, no new example test class, no existing expectation edited.
- Negative paths (retry exhaustion, timeout failure, delay timing, rejection of invalid settings) are proven in the unit-test pipeline harness, not in the example suites, because the example suites must pass.
- `tools/check-testcases.py` accepts the new keys, checks the types of their values, and reports 0 errors on all three example suites.
- Docs are updated in the same change: `doc/test-file-format.md`, `doc/test-execution-flow.md`, the DSL section and "Core Components" of CLAUDE.md, `.lattice/insights/architecture.md` "Current Architecture" (the execution order changes), and the skills references that say retry and polling have no workaround.
- Defer rather than compromise if: what `ITestProcessor.After` means across attempts can't be settled.

## Open Questions

- [x] Where do `delayBeforeMs` and `delayAfterMs` sit? Decision: as keys of `api`, siblings of `retry`. Reason: they pace the whole test rather than describe the request or the response, and the roadmap names the keys without a location.
- [x] Does `attempts` count the first send? Decision: yes, it is the total number of sends, so `1` means no retry. Reason: it makes the value in the failure message ("after 3 attempts") equal to the number of requests actually sent.
- [x] What happens when `timeoutMs` exceeds the HTTP client's own timeout? Decision: it is a definition error, not silently capped. Reason: a silently capped limit is an inert setting, which the repository's operational learnings warn against.
- [x] What does `After` mean across attempts? Decision: it is called once, with the final attempt's response, before that attempt's verification outcome is raised. Reason: it keeps today's order of `After` before `Verify` for a single attempt and matches the rule that `extract` and the saved response happen once. This is the point the roadmap's defer trigger covers; if design cannot hold it, the feature defers.
- [x] Does `delayAfterMs` apply after a failing test? Decision: yes. Reason: a failed test may still have left asynchronous work in flight that the next test touches.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 12 (FLOW-006)
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 6 (retry or poll-until, delays, per-request timeout)
- Depends on: [ASSERT-008 Assertion Expressions and More Matchers](assert-008-assertion-expressions.md); FIX-003 Drop FluentAssertions 8; report every failure (no spec file)
- Builds on (shipped): [FLOW-001 Variable Extraction + Injection](extraction-and-injection.md) — `extract` runs once, from the passing attempt
- Related: [ASSERT-010 Failures That Show the Request](assert-010-failure-request-diagnostics.md) — diagnostics for the final attempt; [MOCK-001 Call Verification and Response Sequencing](mock-001-call-verification-and-sequencing.md) — sequenced stubs advance across attempts; [FLOW-005 Generated Data and Test Variables](flow-005-generated-data-and-vars.md) — `vars` are evaluated once across attempts
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
