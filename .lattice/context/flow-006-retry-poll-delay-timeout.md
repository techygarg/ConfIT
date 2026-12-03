---
feature: Retry, Poll-Until, Delay and Timeout
requirement_doc: .lattice/requirements/features/flow-006-retry-poll-delay-timeout.md
created: 2026-11-23
status: complete
---

# FLOW-006 — Retry, Poll-Until, Delay and Timeout

> `api.retry` re-sends and re-verifies a request until the test's own verification passes or the attempts are used up; `delayBeforeMs` / `delayAfterMs` pace a test; `api.request.timeoutMs` bounds each attempt. A test that uses none of them runs exactly as today.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 12. Depends on FIX-003 (matching never mutates the expected body, so re-verifying is safe) and ASSERT-008 (an assertion is a poll condition). The roadmap's defer trigger is "what `ITestProcessor.After` means across attempts can't be settled": it is settled below (called once, with the final attempt's response).

## Design: Level 1 -- Capabilities

Taken from [flow-006-retry-poll-delay-timeout.md](../requirements/features/flow-006-retry-poll-delay-timeout.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `RetryPolicy` | new, public model | `Model/RetryPolicy.cs` | `attempts`, `intervalMs` as written in the test (`int?`, so a missing value is detectable) | `MatchSettings` input shape (`Matcher`) |
| `TestApi` | modified | `Model/TestApi.cs` | `Retry`, `DelayBeforeMs`, `DelayAfterMs` (`int?`) | `ApiInteraction` stays unchanged: only the *test's* api gets pacing, a mock interaction does not |
| `HttpTestRequest` | modified | `Model/HttpTestRequest.cs` | `TimeoutMs` (`int?`) | `Params`, `Graphql` siblings |
| `ExecutionPlan` | new, internal | `Runner/ExecutionPlan.cs` | The validated settings of one test: attempts, interval, delays, timeout. `ExecutionPlan.From(TestApi, TimeSpan clientTimeout)` is the only constructor path and throws `InvalidDataException` naming the key | `MatchSettings.From` |
| `TestHttpClient` | modified | `Runner/Http/TestHttpClient.cs` | Internal `Execute(TestApi, HttpExchange, TimeSpan? timeout)`; the existing overloads delegate with no timeout. Internal `Timeout` accessor. `HttpMethodOf` resolves the method (shared with the plan) | the two existing `Execute` overloads |
| `HttpExchange` | modified | `Runner/Http/HttpExchange.cs` | `Reset()` so the failure report describes the final attempt, not an accumulation | `BeginRequest` / `RecordResponse` |
| `ConfITAssertionException` | modified | `ConfITAssertionException.cs` | Internal constructor taking the attempt count; the message gains a `Failed after N attempts` header | the public constructor |
| `BaseTest` | modified | `BaseTest.cs` | `RunTest` builds the plan, awaits the delay, calls the new private `SendUntilVerified`, and awaits the after-delay in its `finally`. The attempt loop lives in `SendUntilVerified`, so `RunTest` stays a coordinator | `RunTest`, `Verify` |
| `JobsController` | new, example | `example/User.Api/Controller/JobsController.cs` | A job that is pending for two reads and done on the third; a slow-first endpoint | `SomeMoreExamplesController` |

```mermaid
flowchart LR
    Y[test YAML] --> M[TestApi / HttpTestRequest / RetryPolicy]
    M --> P[ExecutionPlan.From]
    P --> B[BaseTest.RunTest]
    B --> S[SendUntilVerified]
    S --> C[TestHttpClient.Execute + timeout]
    S --> V[BaseTest.Verify]
    C --> E[HttpExchange.Reset per attempt]
```

Challenge to each new component: `RetryPolicy` could be two ints on `TestApi`, but the spec's `retry: { attempts, intervalMs }` shape is a nested block, so a class is the DSL, not ceremony. `ExecutionPlan` could be inlined in `RunTest`, but five validations and a unit-testable boundary (the harness tests the messages without a request) justify it, exactly as `MatchSettings` did. No retry-specific interface, no strategy object: one loop, one caller.

Layer mapping (`architecture.md` "Recommended Direction"): models stay data (`Model/`); the plan is orchestration support next to the runner; the HTTP concern (timeout) stays in `Runner/Http`; `BaseTest` remains the one orchestrator. Dependencies point inward: `ExecutionPlan` depends on `Model/` only; `TestHttpClient` does not know retries exist (it only learns a per-call timeout).

## Design: Level 3 -- Interactions

```mermaid
sequenceDiagram
    participant B as BaseTest.RunTest
    participant P as ExecutionPlan
    participant L as SendUntilVerified
    participant H as TestHttpClient
    participant V as Verify
    B->>B: inject, validate matcher/assert specs (once)
    B->>P: From(api, client.Timeout)  (invalid => InvalidDataException naming the key, no request)
    B->>B: mocks, vars, Before (once)
    B->>B: await delayBeforeMs (once)
    B->>L: run(plan)
    loop attempt 1..N
        L->>H: Execute(api, exchange.Reset(), timeout)
        H-->>L: response (or HttpRequestException / TimeoutException)
        L->>L: read body
        alt not the last attempt
            L->>V: Verify
            V-->>L: ok -> Log + After (once) -> return
            V-->>L: throws -> await intervalMs -> next attempt
        else last attempt (or no retry)
            L->>L: Log, After, then Verify (today's order)
        end
    end
    B->>B: extract, SaveApiResponse (once); record status
    B->>B: finally: flush console, await delayAfterMs if the plan was built
```

Rules the flow encodes:

- **What is retried:** any exception from the send, the body read or `Verify` on a non-final attempt: verification failures, transport errors, timeouts, and whatever a consumer's overridden `Verify` throws. Everything decidable from the definition is checked before the loop (variables, specs, settings, the HTTP method), so nothing there is ever retried.
- **`After` runs once.** On the final attempt (and for any test without retry) the order is today's: `Log`, `After`, `Verify`. On a non-final attempt that passes, `After` runs after the verification that proved it was the last one. The one observable difference: for a retried test that passes before its last attempt, a processor that mutates the body in `After` no longer influences verification (it ran first). Documented.
- **Final failure:** a `ConfITAssertionException` is rethrown with the attempt count in its message and the last attempt's failures; any other exception is rethrown unchanged (type preserved) and a console line states the attempt count.
- **Once-only effects:** `Before`, mock registration, `vars`, `extract`, `SaveApiResponse` and status recording happen once. `After` and `Log` happen once, for the attempt that ended the loop.
- **Delays:** `delayBeforeMs` once, after `Before` and before the first send; `delayAfterMs` once in `RunTest`'s `finally`, after the console flush, whenever the plan was built (passed or failed); never for skipped tests or tests whose settings were rejected. It is not part of the recorded duration.
- **Diagnostics:** `HttpExchange.Reset()` before every attempt, so ASSERT-010's block describes the final attempt.
- **Timeout:** a per-attempt `CancellationTokenSource(timeout)` around `SendAsync`; when it is the cause of the cancellation the client throws `TimeoutException` naming the limit and `api.request.timeoutMs`; the client's own timeout is untouched (it still surfaces as the `TaskCanceledException` it does today).

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;
public class RetryPolicy { public int? Attempts { get; set; } public int? IntervalMs { get; set; } }
public class TestApi : ApiInteraction
{
    public RetryPolicy? Retry { get; set; }
    public int? DelayBeforeMs { get; set; }
    public int? DelayAfterMs { get; set; }
}
public class HttpTestRequest : HttpPayload { public int? TimeoutMs { get; set; } }

namespace ConfIT.Runner;
internal sealed record ExecutionPlan(int Attempts, TimeSpan Interval, TimeSpan DelayBefore, TimeSpan DelayAfter, TimeSpan? Timeout)
{
    /// <exception cref="InvalidDataException">names the key; before any request</exception>
    internal static ExecutionPlan From(TestApi api, TimeSpan clientTimeout);
}

namespace ConfIT.Runner.Http;
public class TestHttpClient
{
    internal TimeSpan Timeout { get; }
    internal Task<HttpResponseMessage> Execute(TestApi testApi, HttpExchange exchange, TimeSpan? timeout);
    internal static HttpMethod HttpMethodOf(string method);    // NotSupportedException as before
}
internal sealed class HttpExchange { internal void Reset(); }

namespace ConfIT;
public sealed class ConfITAssertionException { internal ConfITAssertionException(IReadOnlyList<string> failures, int attempts); }
public abstract class BaseTest
{
    private Task<(HttpResponseMessage, JToken)> SendUntilVerified(TestCase, ITestProcessor?, ExecutionPlan, HttpExchange);
}
```

Validation messages (each names the key; `ExecutionPlan.From`):

| Input | Message shape |
|---|---|
| `retry` without `attempts` | `api.retry.attempts is required when api.retry is set` |
| `attempts < 1` | `api.retry.attempts must be at least 1, got 0` |
| `intervalMs`, `delayBeforeMs`, `delayAfterMs` < 0 | `api.retry.intervalMs must be 0 or more, got -5` (key named per field) |
| `timeoutMs` < 1 | `api.request.timeoutMs must be at least 1, got 0` (a zero limit would fail every request at once) |
| `timeoutMs` > client timeout | `api.request.timeoutMs 200000 is larger than the HttpClient's own timeout of 100000 ms; raise HttpClient.Timeout or lower the value` (an infinite client timeout never triggers it) |
| unsupported HTTP method | the existing `NotSupportedException`, now raised before mocks and `Before` |

Unchanged contracts (spec Technical Constraints): `BaseTest` constructors and `Execute`/`Verify`/`SaveApiResponse` signatures, `ITestProcessor`, `TestHttpClient.Execute(TestApi)`, `ResultMatcher.MatchResponseBody`/`MatchResult`, 3-column rows. Every L3 interaction maps to an L4 member above (plan, timeout overload, reset, exception overload, loop).

## Design Summary

**Components and locations:** `RetryPolicy`, `TestApi`, `HttpTestRequest` (model); `ExecutionPlan` (validation); `TestHttpClient` + `HttpExchange` (timeout, reset); `ConfITAssertionException` (attempt count); `BaseTest` (`RunTest` coordinator + private `SendUntilVerified`); example `JobsController`.

**Key contracts:** the DSL keys `api.retry.{attempts,intervalMs}`, `api.delayBeforeMs`, `api.delayAfterMs`, `api.request.timeoutMs`; the validation table above; the once/each rules in Level 3.

**Architectural constraints:** no change to `BaseTest`'s constructors or protected surface; `TestHttpClient` public API unchanged (an internal overload only); no new package; net9.0 and net10.0 identical; a test without the new keys takes the legacy path unchanged.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with the requirement spec, one clarification and no override. The spec says `After` is called "before that attempt's verification outcome is raised"; for a passing non-final attempt it runs after the verification that decided the attempt (the loop cannot know an attempt is final before verifying it). A failing final attempt keeps today's order. Logged for review.

**Design status: Approved — ready for implementation**

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- Spec Technical Constraints apply as written (see the requirement doc).
- Negative paths (exhaustion, timeout, delay timing, rejected settings) are proven in the pipeline harness; example suites only carry passing cases and assert the read count to prove the retries happened.
- Example intervals are 200 ms or less; no example assertion depends on elapsed time.

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 (Components); Level 1 from the spec. | The spec is the capabilities level. | Capabilities walk-through (user away; spec already scenario-complete). |
| 2026-11-23 | [Level 2] `RetryPolicy` is a class with `int?` members; pacing keys sit on `TestApi`, not `ApiInteraction`. | The DSL is a nested block; a missing `attempts` must be detectable and named. A mock interaction has no use for pacing. | Two ints on `TestApi` (does not match `retry: {…}`); `ApiInteraction` (leaks into mocks). |
| 2026-11-23 | [Level 2] `ExecutionPlan.From` validates every setting in one place. | Same shape as `MatchSettings.From`; the harness tests messages without a request. | Validation inline in `RunTest` (a long coordinator); at load in `TestReader` (the client timeout is only known at run time). |
| 2026-11-23 | [Level 2] The attempt loop is a private `SendUntilVerified`, not a new public or internal collaborator. | One caller, no second implementation; keeps `RunTest` a coordinator without a new type that needs `Verify`, `After` and `Log` handed over. | A `RetryRunner` class (would need a delegate for each of those). |
| 2026-11-23 | [Level 3] Any exception from send, read or `Verify` on a non-final attempt is retried; everything definition-decidable runs before the loop. | A consumer's overridden `Verify` throws its own exception types and must retry too; the unsupported-method error is moved before the loop so it is never retried. | An allow-list of retried exception types (breaks overridden `Verify`). |
| 2026-11-23 | [Level 3] A passing non-final attempt runs `Log` + `After` after its verification; the final attempt keeps `Log`, `After`, `Verify`. | The loop cannot know an attempt is final before verifying it, and `attempts: 1` must stay byte-for-byte today's order. Only a retried test that passes early loses "a mutating `After` affects verification". | `After` per attempt (spec says once); verifying a clone then re-verifying (double work, same mutation caveat). |
| 2026-11-23 | [Level 3] `delayAfterMs` is awaited in `RunTest`'s `finally`, after the console flush, only when the plan was built; not counted in the duration. | Passed or failed both pace the next test; a rejected or skipped test never started anything to wait for. | Awaiting before status recording (inflates the reported duration). |
| 2026-11-23 | [Level 3] Our own timeout becomes `TimeoutException` naming the limit; the client's own timeout is left as is. | The report must name the 500 ms limit; "as today" is required when no `timeoutMs` is set. | A new public exception type (a public surface for one message). |
| 2026-11-23 | [Level 4] Final failure keeps the original exception type; only `ConfITAssertionException` carries the count in its message (internal constructor). | Spec: a transport error keeps its type; the count is added to the console block for those. | Wrapping every failure (loses the type). |
| 2026-11-23 | [Level 4] Values are plain integers: no `{{variable}}` injection into them. | Spec says integers; the injector walks strings, and a string value would have to be parsed and re-validated for no stated need. | Accept numeric strings (a second parse path). |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-24 | [Impl] `timeoutMs` must be at least 1 (the spec only rejects negatives): 0 would cancel every request before it is sent. The unsupported-method error now surfaces before mocks and `Before`, not after. The test stub observes cancellation (`WaitAsync(token)`), as a real handler does, or a timeout test would hang. The first diagnostics test was vacuous (the status is overwritten each attempt); sabotage without `Reset()` showed it, and the replacement asserts on headers that would leak. | Spec silent on 0; moving the method check is what makes it never retried; the stub change keeps every other test unchanged. | Allow 0 as 'no limit' (an inert-looking value); leave the method check in `Execute` and retry it |

## Key Files

- `src/ConfIT/Model/RetryPolicy.cs`, `TestApi.cs`, `HttpTestRequest.cs`
- `src/ConfIT/Runner/ExecutionPlan.cs`; `src/ConfIT/Runner/Http/TestHttpClient.cs`, `HttpExchange.cs`
- `src/ConfIT/ConfITAssertionException.cs`; `src/ConfIT/BaseTest.cs`
- `example/User.Api/Controller/JobsController.cs`; `example/User.ComponentTests/TestCase/14-retry-and-timeout.yaml`; `example/User.IntegrationTests/TestCase/17-retry-and-timeout.yaml`
- `test/ConfIT.UnitTest/Pipeline/RetryPipelineTests.cs`, `Util/ExecutionPlanTests.cs`
- `tools/check-testcases.py`; docs `doc/test-file-format.md`, `doc/test-execution-flow.md`; `CHANGELOG.md`, `CLAUDE.md`
