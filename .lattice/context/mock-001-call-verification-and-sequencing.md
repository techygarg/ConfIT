---
feature: Call Verification and Response Sequencing
requirement_doc: .lattice/requirements/features/mock-001-call-verification-and-sequencing.md
created: 2026-11-24
status: complete
---

# MOCK-001 — Call Verification and Response Sequencing

> A mock interaction can `verify` how often the service called it, can serve a list of `responses` in call order (the last repeating), and a test with `mock.strict: true` fails on any outbound call no stub matched, naming the closest stub. All three are judged once, after the last attempt, in the test's single failure list.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 13. Depends on FIX-003 (one failure list) and builds on FLOW-006 (verification after the final attempt). The roadmap's defer trigger, "WireMock 2.8 scenarios turn out not to be deterministic", does not arise: sequencing uses a counter this library owns instead of WireMock scenarios (see the Decisions Log).

## Design: Level 1 -- Capabilities

Taken from [mock-001-call-verification-and-sequencing.md](../requirements/features/mock-001-call-verification-and-sequencing.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `CallVerification` | new, public model | `Model/CallVerification.cs` | `verify:` as written: `Count` or `Min`/`Max`, optional `Body` and `Headers` that restrict which calls are counted (`int?`, `JToken?`, `Dictionary`) | `HttpPayload` fields |
| `MockInteraction` | modified | `Model/TestMock.cs` | Gains `Responses` (`List<HttpTestResponse>?`) and `Verify` (`CallVerification?`); a helper lists the response entries in order | `ApiInteraction.Response` |
| `TestMock` | modified | `Model/TestMock.cs` | Gains `Strict` (`bool`) | `Interactions` |
| `MockStub` | new, internal | `Runner/Mock/MockStub.cs` | One registered interaction: its guid, `GET /path?params` description and the validated `CallVerification` | the interaction list in `Initialize` |
| `SequencedResponseProvider` | new, internal | `Runner/Mock/SequencedResponseProvider.cs` | `IResponseProvider` holding one prebuilt WireMock response per entry and an atomic call counter; call n gets entry min(n, last) | `Response.Create()` (the existing single response) |
| `CallChecker` | new, internal | `Runner/Mock/CallChecker.cs` | Pure functions: `CountFailure(stub, actual)` and `UnmatchedFailures(entries, stubs)` turn counts and log entries into the failure strings | `ResponseVerifier` |
| `HttpMockServer` | modified | `Runner/Mock/HttpMockServer.cs` | `Initialize` validates, registers (one mapping per interaction, guid defined by us, a sequenced provider when `responses` is used) and remembers the stubs and `Strict`; internal `Verify()` reads `LogEntries` and returns the failures | `Initialize`, `SetUpMock` |
| `TestCaseResolver` | modified | `Reader/TestCaseResolver.cs` | Hydrates `bodyFromFile` / `override` for every entry of `responses`, as it does for `response` | the `HydratePayload(interaction.Response)` line |
| `VariableInjector` | modified | `Variable/VariableInjector.cs` | Injects into every entry of `responses`, and into `verify.body` / `verify.headers` | `InjectIntoInteraction` |
| `BaseTest` | modified | `BaseTest.cs` | `RunTest` calls a new private `SendVerifyAndCheckMocks`: runs `SendUntilVerified`, then asks the mock server, and throws one merged `ConfITAssertionException` | `SendUntilVerified` (unchanged) |
| `JustAnotherServiceProvider` | modified, example | `example/User.Api/Operation/Provider/` | Retries once on a 5xx, so a 500-then-200 sequence is observable | the three `Verify…` methods |

```mermaid
flowchart LR
    Y[mock.interactions YAML] --> M[MockInteraction: Response | Responses, Verify]
    M --> R[TestCaseResolver / VariableInjector]
    R --> H[HttpMockServer.Initialize]
    H -->|one mapping + guid per interaction| W[(WireMock server)]
    H --> S[MockStub registry]
    B[BaseTest.RunTest] --> L[SendUntilVerified loop]
    L -->|service calls the stubs| W
    B -->|after the loop| V[HttpMockServer.Verify]
    V -->|LogEntries by MappingGuid| W
    V --> C[CallChecker]
    C --> F[one ConfITAssertionException]
```

Challenge: `CallChecker` could live inside `HttpMockServer`, but the message formatting is pure and unit-testable without a server, and keeps `HttpMockServer` from growing a second concern (registering versus judging). `MockStub` could be a tuple; it carries five things used in registration, counting and messages, so a small record earns its place. No interface, no strategy.

Layer mapping (`architecture.md` "Recommended Direction"): models are data; the mock concerns stay in `Runner/Mock`; `BaseTest` stays the orchestrator and only learns "ask the mock server after the loop". `Runner/Mock` depends on `Model` and WireMock, never on `BaseTest`. Hydration and injection stay in `Reader/` and `Variable/`, which already own the `response` equivalents.

## Design: Level 3 -- Interactions

```mermaid
sequenceDiagram
    participant B as BaseTest.RunTest
    participant H as HttpMockServer
    participant L as SendUntilVerified
    participant S as Service under test
    participant W as WireMock
    B->>B: inject (responses, verify.body/headers too), resolve bodyFromFile per entry
    B->>H: Initialize(mock)  (reset; validate; register one mapping per interaction)
    H->>W: Given(request).WithGuid(id).RespondWith(Response | SequencedResponseProvider)
    B->>L: run attempt loop (FLOW-006)
    loop attempts
        L->>S: HTTP call
        S->>W: outbound calls
        W-->>S: stub responses (entry n of responses, last repeats)
    end
    L-->>B: response verified, or ConfITAssertionException
    B->>H: Verify()
    H->>W: LogEntries
    H-->>B: call-count and (if strict) unmatched-request failures
    B->>B: response failures first, then mock failures: one ConfITAssertionException
```

Rules the flow encodes:

- **Once, after the loop.** Mock verification is *not* part of an attempt: if it were, a `verify` count could be met by retrying (a retried test would make the count grow until it matched). Calls from every attempt are counted; the verdict comes after the final attempt.
- **One verdict.** When the response check failed with a `ConfITAssertionException`, its failures come first and the mock failures follow in the same exception (keeping the `Failed after N attempts` header when the test retried and the response check was what failed). When the response check passed but a mock check failed, the exception carries the mock failures alone. Any other exception from the loop (a transport error, a consumer's own `Verify` exception, a timeout) propagates unchanged and mock failures are not added. A consumer who overrides `Verify` still gets the mock check: it is declared in the test, not in `Verify`.
- **Sequencing.** `responses` entry `n` answers call `n`; calls past the end get the last entry. Each interaction is exactly one mapping with its own counter, so sequences advance independently; the counter lives in the provider, which is created by `Initialize`, so every test starts again at entry 1.
- **Counting.** The count for an interaction is the number of log entries whose `MappingGuid` is its guid and which pass the optional `verify.body` (the same `JsonMatcher` the stubs use) and `verify.headers` (exact, case-insensitive names). Entries that matched no stub are never counted for a stub.
- **Strict.** Only for a test with a `mock:` block and `strict: true`: every log entry with no `MappingGuid` is an unmatched request, reported once per distinct `METHOD /path?query` with a count, plus the closest stub (the entry's `PartialMappingGuid` looked up in the registry, or "no stubs are registered" / "no stub came close"). An uncalled stub is not a strict failure; only `verify` makes a stub require calls.
- **Definition errors, before the first request:** both `response` and `responses`; an empty `responses` list; `verify` on an interaction with no response at all; `verify` with none of `count`/`min`/`max`, with `count` and `min`/`max` together, with a negative number, or with `min` > `max`. Each names `mock.interactions[i]` and the stub. An interaction with neither `response` nor `responses` and no `verify` is skipped, as today.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;
public class CallVerification
{
    public int? Count { get; set; }                       // exactly; 0 = never called
    public int? Min { get; set; }                         // at least
    public int? Max { get; set; }                         // at most
    public JToken? Body { get; set; }                     // count only calls whose body matches
    public Dictionary<string, string>? Headers { get; set; }   // count only calls carrying these headers
}
public class MockInteraction : ApiInteraction
{
    public List<HttpTestResponse>? Responses { get; set; }     // instead of Response; served in call order, the last repeats
    public CallVerification? Verify { get; set; }
}
public class TestMock
{
    public List<MockInteraction> Interactions { get; set; }
    public bool Strict { get; set; }
}

namespace ConfIT.Runner.Mock;
public class HttpMockServer : IDisposable                      // public surface unchanged
{
    internal IReadOnlyList<string> Verify();                   // call-count failures, then unmatched-request failures; empty = ok
}
internal sealed record MockStub(Guid Id, string Description, CallVerification? Verify);
internal sealed class SequencedResponseProvider : IResponseProvider
{
    internal SequencedResponseProvider(IReadOnlyList<IResponseProvider> responses);
    // ProvideResponseAsync(IMapping, HttpContext, IRequestMessage, WireMockServerSettings): entry min(calls, last)
}
internal static class CallChecker
{
    internal static string? CountFailure(MockStub stub, int actual);
    internal static IReadOnlyList<string> UnmatchedFailures(IEnumerable<ILogEntry> unmatched, IReadOnlyList<MockStub> stubs);
}

namespace ConfIT;
public abstract class BaseTest
{
    private Task<(HttpResponseMessage, JToken)> SendVerifyAndCheckMocks(TestCase, ITestProcessor?, ExecutionPlan, HttpExchange);
}
```

Failure message shapes (the `Description` is `METHOD /path` plus `?query` when the stub matches params):

| Case | Message |
|---|---|
| exact | `Mock call count for GET /api/demo: expected 2 calls, got 1` |
| exact, restricted | `… expected 2 calls matching body {"email":"a@b.c"}, got 1` |
| zero | `… expected no calls, got 1` |
| range | `… expected 1 to 3 calls, got 4`; min only `expected at least 1 call, got 0`; max only `expected at most 1 call, got 2` |
| strict | `Unmatched outbound request (2 calls): GET /api/other?x=1 — closest stub: GET /api/demo` / `— no stubs are registered` |

Unchanged contracts (spec Technical Constraints): `BaseTest` constructors and `Execute`/`Verify`/`SaveApiResponse` signatures; `HttpMockServer`'s public constructor, `Initialize` and `Dispose`; `ResultMatcher`/`MatchResult`; 3-column rows; `TestHttpClient`. Every L3 interaction maps to an L4 member above (validation and registration in `Initialize`, sequencing in the provider, counting and strict in `Verify` and `CallChecker`, the merge in `SendVerifyAndCheckMocks`).

## Design Summary

**Components and locations:** `CallVerification`, `MockInteraction`, `TestMock` (model); `MockStub`, `SequencedResponseProvider`, `CallChecker`, `HttpMockServer` (`Runner/Mock`); `TestCaseResolver`, `VariableInjector` (the two other places that only knew `response`); `BaseTest` (`SendVerifyAndCheckMocks`); the example provider's one retry.

**Key contracts:** `mock.strict`; per interaction exactly one of `response` / `responses`, optional `verify: { count | min/max, body, headers }`; the validation list and message shapes above; verification once after the attempt loop and merged into one exception.

**Architectural constraints:** no change to `BaseTest`'s constructors or protected surface; `HttpMockServer`'s public API unchanged (internal additions only); no new package; net9.0 and net10.0 identical; a test without the new keys behaves exactly as before, including a test with no `mock:` block, where an unmatched call is still a silent 404.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with the requirement spec, no overrides. The spec's open question (the YAML spelling of `verify`) is settled: `count`, `min`, `max`, `body`, `headers`, as the scenarios proposed. One mechanism departs from the roadmap's wording ("WireMock scenarios") without changing behaviour: sequencing uses a library-owned counter (logged for review).

**Design status: Approved — ready for implementation**

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- Spec Technical Constraints apply as written (see the requirement doc).
- Negative paths (count mismatch, range mismatch, strict failure, definition errors) are proven against a real WireMock server and in the pipeline harness; the example suites carry only passing cases, plus `verify` counts that can only pass if the requests really happened.
- The out-of-process proof is the AppLauncher suite; the integration suite has no mocks and must stay green after the provider change.

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-24 | [Entry] Start at Level 2 (Components); Level 1 from the spec. | The spec is the capabilities level; it is scenario-complete. | Capabilities walk-through (user away). |
| 2026-11-24 | [Level 2] Sequencing uses a library-owned `SequencedResponseProvider` (atomic counter), not WireMock scenarios. Checked against the real assembly: `IRespondWithAProvider.RespondWith(IResponseProvider)` and `WithGuid` exist, `Response` is itself an `IResponseProvider`. | One mapping and one guid per interaction (counting and strict stay trivial); no scenario state names to collide across interactions or tests; deterministic by construction, so the roadmap's defer trigger is moot. | `InScenario` / `WhenStateIs` / `WillSetStateTo` with one mapping per entry (N guids per interaction, shared scenario state, the very determinism risk the roadmap flagged); `WithCallback` (hand-built `ResponseMessage`, loses the existing builder). |
| 2026-11-24 | [Level 2] Counting and strict read the server's own log (`LogEntries`, `MappingGuid`, `PartialMappingGuid`). | The engine already records every request and the closest partial match; no second recording layer. | A recording `DelegatingHandler` (does not see out-of-process calls); counting inside the provider (misses unmatched calls and the body restriction). |
| 2026-11-24 | [Level 2] `CallChecker` and `MockStub` are small internal types, not inlined in `HttpMockServer`. | Pure formatting is unit-testable without a server; registration and judging stay separate concerns. | Inline in `HttpMockServer` (a ~200-line class with two jobs). |
| 2026-11-24 | [Level 3] Mock verification runs once after the attempt loop, not inside an attempt. | Inside the loop a retry would satisfy a `verify` count (the count grows with each attempt); the spec says after the final attempt. | Verify inside `Verify` (couples to the protected virtual and to retry). |
| 2026-11-24 | [Level 3] Response failures come first, mock failures follow, in one `ConfITAssertionException`; non-assertion exceptions propagate unchanged and get no mock failures. | The single-verdict rule of FIX-003; a transport error or a consumer's own exception type must not be disguised. | Always merge (would change the exception type for a transport error). |
| 2026-11-24 | [Level 3] `strict` applies only to a test with a `mock:` block; an uncalled stub is not a strict failure. | Keeps the "discover what a service calls" workflow (no `mock:` block, 404s) intact; `verify` is what requires calls (spec decisions). | Suite-wide strict (a larger behaviour change, out of scope). |
| 2026-11-24 | [Level 4] `verify` spelling: `count`, `min`, `max`, `body`, `headers`; `count` excludes `min`/`max`; `verify` needs one of them. | The spec's proposal; one meaning per key, and a `verify: {}` that checks nothing is an inert field, which the repository's learnings warn against. | `times:` / `atLeast:` / `atMost:` (three spellings of one idea). |
| 2026-11-24 | [Level 4] An interaction with neither `response` nor `responses` and no `verify` is still skipped silently. | Backward compatibility ("a file that does not use the new keys behaves as today"). | Make it an error (a breaking change outside this feature). |
| 2026-11-24 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-24 | [Impl] The WireMock API was checked against the real 2.8.0 assembly before the design was written down (`IResponseProvider.ProvideResponseAsync(IMapping, HttpContext, IRequestMessage, WireMockServerSettings)`, `ILogEntry.MappingGuid`/`PartialMappingGuid`, `WithGuid`). `strict: true` with no interactions still rejects every call ("no stubs are registered"), so `_strict` is read before the early return. `VerifyAsync` re-reads a failing result for up to 300 ms because the server logs a call just after it writes the response; passing tests never wait. A bare string body (`body: "{{x}}"`) is not variable-injected for `response` or `responses` (existing behaviour: only objects and arrays are walked), so the tests use object bodies. | A late log entry would otherwise be a rare false failure; reading `Strict` early is the only way a stub-less strict mock can mean anything. | Verify synchronously (a small race); only read `Strict` with interactions |

## Key Files

- `src/ConfIT/Model/CallVerification.cs`, `TestMock.cs`
- `src/ConfIT/Runner/Mock/HttpMockServer.cs`, `MockStub.cs`, `SequencedResponseProvider.cs`, `CallChecker.cs`
- `src/ConfIT/Reader/TestCaseResolver.cs`; `src/ConfIT/Variable/VariableInjector.cs`; `src/ConfIT/BaseTest.cs`
- `example/User.Api/Operation/Provider/JustAnotherServiceProvider.cs`; `example/User.ComponentTests/TestCase/15-mock-verification.yaml`; `example/User.ComponentTests.AppLauncher/TestCase/04-mock-verification.yaml`
- `test/ConfIT.UnitTest/Server/Mock/` (real WireMock), `Pipeline/MockVerificationPipelineTests.cs`
- `tools/check-testcases.py`; docs `doc/mock-interactions.md`, `doc/test-file-format.md`; `CHANGELOG.md`, `CLAUDE.md`
