---
feature: Delays, Faults and Non-JSON Stubs
requirement_doc: .lattice/requirements/features/mock-002-delays-faults-non-json-stubs.md
created: 2026-11-24
status: complete
---

# MOCK-002 — Delays, Faults and Non-JSON Stubs

> A mock response can wait (`delayMs`), break the connection (`fault: emptyResponse | malformedChunk`) and carry a text or XML body with its own content type (`bodyText`, `contentType`), alone or as an entry of a `responses` sequence. Misplaced or impossible values fail before the request.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 14. Builds on MOCK-001 (`responses`, the `IResponseProvider` seam, verify counting). The roadmap's WireMock-templating sub-item is deferred (`.lattice/insights/deferred-must-haves.md`).

## Spike finding that shapes this design

Checked in this session against the real WireMock.Net 2.8.0 engine, then discarded. **The engine's built-in faults do not fail at the connection level.** `FaultType.EMPTY_RESPONSE` answers a normal `200` with an empty body; `FaultType.MALFORMED_RESPONSE_CHUNK` answers a `200` whose body is garbage bytes. Using them would break the spec's acceptance criteria ("the call fails at the connection level"). A custom `IResponseProvider` that calls `HttpContext.Abort()` does: a dropped connection surfaces to the client as `HttpRequestException` (inner `IOException`) at send, a truncated response as `HttpRequestException` while the content is read; later requests are unaffected and the call is still logged with its mapping guid, so MOCK-001's `verify` counts it. The delay (`Response.WithDelay`) and content-type handling behave as expected.

## Design: Level 1 -- Capabilities

Taken from [mock-002-delays-faults-non-json-stubs.md](../requirements/features/mock-002-delays-faults-non-json-stubs.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `HttpTestResponse` | modified | `Model/HttpTestResponse.cs` | Gains `DelayMs` (`int?`), `Fault` (`string?`), `ContentType` (`string?`); `BodyText` already exists (ASSERT-009) and means the stub's text on a mock response | `StatusCode`, `BodyText` |
| `MockFault` | new, internal | `Runner/Mock/MockFault.cs` | The supported fault names as a `["name"] =` dictionary (`emptyResponse`, `malformedChunk`), case-insensitive lookup; read by `tools/check-testcases.py` | `SemanticMatcher` built-ins, `ValueGenerators` |
| `MockResponseRules` | new, internal | `Runner/Mock/MockResponseRules.cs` | `Validate(stub, where)`: the value rules for one mock response; `RejectMockOnlyFields(apiResponse, testName)`: `delayMs`/`fault`/`contentType` do not belong on `api.response` | `CallChecker.Validate`, `ExecutionPlan.From` |
| `FaultResponseProvider` | new, internal | `Runner/Mock/FaultResponseProvider.cs` | `IResponseProvider` that waits `delayMs`, then aborts the connection (`emptyResponse`: before any byte; `malformedChunk`: status line, headers promising 100 bytes and a partial body, then abort) | `SequencedResponseProvider` |
| `HttpMockServer` | modified | `Runner/Mock/HttpMockServer.cs` | `ValidateResponses` also runs `MockResponseRules.Validate` per entry; `BuildResponse` handles `fault`, `delayMs`, `contentType`, `bodyText` and the JSON default | `BuildResponse` |
| `VariableInjector` | modified | `Variable/VariableInjector.cs` | Injects `bodyText` and `contentType` of every mock response entry | the `ResponseEntries` loop |
| `BaseTest` | modified | `BaseTest.cs` | `RunTest` calls `RejectMockOnlyFields` right after the assertion-spec validation | the validation block |
| Example provider | modified, example | `example/User.Api/Operation/Provider/`, `Error/` | A configurable timeout, 504 for a timeout and 502 for a broken or unparsable answer, one retry on a 5xx or a dropped connection | `JustAnotherServiceProvider` |

```mermaid
flowchart LR
    Y[mock response YAML: delayMs, fault, contentType, bodyText] --> M[HttpTestResponse]
    M --> I[VariableInjector: bodyText, contentType]
    I --> V[MockResponseRules.Validate]
    V --> B[HttpMockServer.BuildResponse]
    B -->|fault| F[FaultResponseProvider: delay, then Abort]
    B -->|otherwise| W[WireMock Response: WithDelay, Content-Type, body or bodyText]
    B --> S[SequencedResponseProvider entry]
    R[BaseTest.RunTest] --> X[MockResponseRules.RejectMockOnlyFields api.response]
```

Challenge: `MockFault` could be an enum, but the checker reads names from a dictionary in `src/` (the established way) and a string from YAML needs a case-insensitive parse with a message that lists the supported ones; a dictionary does both. `MockResponseRules` could sit in `HttpMockServer`, but the api.response rejection happens in `BaseTest` where there is no server, and the value rules are pure. `FaultResponseProvider` needs to exist (the engine cannot do this). No interface, no strategy.

Layer mapping: models stay data; everything WireMock-specific stays in `Runner/Mock`; `BaseTest` only gains one validation call. `Runner/Mock` depends on `Model` and WireMock, never on `BaseTest`.

## Design: Level 3 -- Interactions

```mermaid
sequenceDiagram
    participant B as BaseTest.RunTest
    participant R as MockResponseRules
    participant H as HttpMockServer
    participant S as Service under test
    participant P as Provider (Response | Fault | Sequenced)
    B->>R: RejectMockOnlyFields(api.response, testName)  (before plan, mocks, request)
    B->>H: Initialize(mock)
    H->>R: Validate(each response entry, label)  (value and combination rules)
    H->>P: register one provider per interaction (guid as in MOCK-001)
    S->>P: outbound call
    alt delayMs
        P->>P: wait delayMs
    end
    alt fault
        P--xS: abort the connection (before any byte, or after a partial body)
    else reply
        P-->>S: status, headers, Content-Type (contentType | headers | application/json), body or bodyText
    end
```

Rules the flow encodes:

- **`delayMs`** waits from receiving the request until the response starts; `0` or absent adds nothing. It applies to fault entries too (slow, then dropped).
- **`fault`**: `emptyResponse` drops the connection before any byte; `malformedChunk` sends the status line and headers promising 100 bytes of body, writes a few, then drops it. Both are connection-level failures for the client; neither is an RST: no connection-reset fault is offered, and it is documented. A faulted call is still logged against its stub, so `verify` and `strict` count it. A fault needs no `statusCode`.
- **Content-Type:** `contentType` if set; otherwise the stub's own `Content-Type` header if there is one; otherwise `application/json` (so every existing JSON stub is unchanged, and a `bodyText` stub with no `contentType` is also served as JSON: set `contentType` for text or XML). This also fixes a defect: today the forced JSON header is applied after the stub's headers and overwrites a custom `Content-Type`.
- **Body:** `bodyText` is sent as written (not JSON-encoded); `body` as today.
- **Sequences:** every rule applies to each `responses` entry, so a sequence can be slow then fast, or faulty then healthy.
- **Rejections:** `RejectMockOnlyFields` runs when the test starts (not at file load: a bad definition fails its own test, not the whole class, as for FLOW-006's settings). `Validate` runs in `Initialize`, also before the first request. A non-integer `delayMs` already fails in deserialization naming `…delayMs`.
- **Example service:** the provider retries once on a 5xx or a dropped connection (not on a timeout, not on an unparsable answer), a timeout is a 504 and any other transport or parse failure a 502; an empty body still deserializes to `null` as today, so the behaviour for an unmatched mock does not change.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;
public class HttpTestResponse : HttpPayload
{
    public int? DelayMs { get; set; }          // mock responses only
    public string? Fault { get; set; }         // mock responses only: emptyResponse | malformedChunk
    public string? ContentType { get; set; }   // mock responses only
    // BodyText: a mock response's text body; on api.response the expected raw text (ASSERT-009)
}

namespace ConfIT.Runner.Mock;
internal static class MockFault
{
    internal static readonly IReadOnlyDictionary<string, FaultKind> Kinds;   // ["emptyResponse"] = ..., ["malformedChunk"] = ...
    internal static FaultKind Parse(string name, string where);              // case-insensitive; InvalidDataException lists the supported names
}
internal enum FaultKind { EmptyResponse, MalformedChunk }
internal static class MockResponseRules
{
    internal static void Validate(HttpTestResponse stub, string where);                      // InvalidDataException naming where and the fields
    internal static void RejectMockOnlyFields(HttpTestResponse apiResponse, string testName); // InvalidDataException naming the test and the field
}
internal sealed class FaultResponseProvider : IResponseProvider
{
    internal FaultResponseProvider(FaultKind kind, TimeSpan delay);
    // ProvideResponseAsync(IMapping, HttpContext, IRequestMessage, WireMockServerSettings): wait, then abort
}
```

Messages (each names where and the fields):

| Rule | Message shape |
|---|---|
| `delayMs` < 0 | `<where>: delayMs must be 0 or more, got -1` |
| unsupported `fault` | `<where>: fault 'connectionReset' is not supported; use emptyResponse or malformedChunk (a connection reset is not offered)` |
| `body` and `bodyText` | `<where>: has both 'body' and 'bodyText'; a stub returns one body` |
| `fault` with `body`/`bodyText` | `<where>: 'fault' cannot be combined with 'body' or 'bodyText'; a faulted call has no body` |
| `contentType` and a `Content-Type` header | `<where>: has both 'contentType' and a Content-Type header; use one` |
| mock-only field on `api.response` | `<test>: api.response.delayMs applies to mock responses only; remove it from the test's own expectation` |

Unchanged contracts (spec Technical Constraints): `BaseTest` constructors and `Execute`/`Verify`/`SaveApiResponse` signatures; `HttpMockServer`'s public constructor, `Initialize` and `Dispose`; `ResultMatcher`/`MatchResult`; 3-column rows; `TestHttpClient`. Every L3 interaction maps to an L4 member above.

## Design Summary

**Components and locations:** `HttpTestResponse` (three optional fields); `MockFault`, `MockResponseRules`, `FaultResponseProvider`, `HttpMockServer.BuildResponse` (`Runner/Mock`); `VariableInjector` (injection); `BaseTest` (one validation call); the example provider with a timeout, 502/504 mapping and one retry.

**Key contracts:** `delayMs`, `fault`, `contentType`, `bodyText` on a mock response (and on each `responses` entry); the rules and messages above; the Content-Type rule (contentType, else the stub's header, else JSON).

**Architectural constraints:** no change to `BaseTest`'s constructors or protected surface; `HttpMockServer`'s public API unchanged; no new package; net9.0 and net10.0 identical; a stub without the new keys behaves as before, except that a stub's own `Content-Type` header is now honoured instead of overwritten.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with the requirement spec, three clarifications and no DSL override. (1) The faults are implemented by this library's own provider, because the engine's built-in faults do not drop the connection (verified); the DSL, names and behaviour match the spec. (2) The validation of mock-only fields on `api.response` runs when the test starts rather than when the file is loaded. (3) The examples' provider timeout is 1000 ms rather than the spec's 200 ms. All three are logged for review.

**Design status: Approved — ready for implementation**

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- Spec Technical Constraints apply as written (see the requirement doc); WireMock templating stays off.
- Rejections and boundary values are proven against a real WireMock server and in the pipeline harness; the example suites carry passing cases only, asserting the service's mapped outcome (a 504 or 502 envelope), not the exact exception.
- The out-of-process proof is the AppLauncher suite; the integration suite has no mocks and must stay green after the provider change.

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-24 | [Entry] Start at Level 2 (Components); Level 1 from the spec. | The spec is the capabilities level. | Capabilities walk-through (user away). |
| 2026-11-24 | [Level 2] Faults use an internal `FaultResponseProvider` that calls `HttpContext.Abort()`, not WireMock's `FaultType`. Verified by a spike against the real 2.8.0 engine: the built-in faults answer `200` with an empty body / garbage body and never drop the connection. | The spec's acceptance criteria require a connection-level failure; the provider seam (MOCK-001) hands us the `HttpContext`; Kestrel owns the abort, so it does not vary by OS. | `FaultType.EMPTY_RESPONSE` / `MALFORMED_RESPONSE_CHUNK` (a normal 200); defer faults (the defer trigger was written for platform differences, and a working path exists). |
| 2026-11-24 | [Level 2] `MockFault` is a name dictionary plus a small enum, read by the checker. | The established pattern (`SemanticMatcher`, `ValueGenerators`) keeps tools from drifting; a case-insensitive parse can list the supported names. | A bare enum (no list for the checker); string constants scattered in the server. |
| 2026-11-24 | [Level 2] The rules live in `MockResponseRules`; the `api.response` check is separate from the stub checks. | One has no server (it runs in `BaseTest`), the other runs in `Initialize`; both are pure. | Everything in `HttpMockServer`. |
| 2026-11-24 | [Level 3] `RejectMockOnlyFields` runs when the test starts, not when the file loads. | A bad definition fails its own test, not every test of the class (as for FLOW-006); hand-wired suites get it too. The spec's "hydrated" is read as "before the request". | A `TestReader` validator (fails the whole class on one test). |
| 2026-11-24 | [Level 3] Content-Type is `contentType`, else the stub's `Content-Type` header, else `application/json`; both `contentType` and a `Content-Type` header is a definition error. | The spec's JSON default rule; two spellings for one header would make one inert. Fixes the overwrite of a custom header. | `contentType` silently winning (an inert header). |
| 2026-11-24 | [Level 3] A `bodyText` stub with no `contentType` is served as `application/json`. | The spec's literal rule; documented so authors set `contentType` for text or XML. | Defaulting to `text/plain` (a rule the spec did not state). |
| 2026-11-24 | [Level 3] The example provider retries once on a 5xx or a dropped connection, never on a timeout or a parse failure; a timeout is 504, anything else broken is 502; an empty body still returns `null`. | Lets one example show "drops once, then recovers" and "keeps dropping: 502"; retrying a timeout would double the wait; an unchanged empty-body path keeps existing behaviour. | Retry only 5xx (no recovery example for a fault); map an empty body to 502 (changes the unmatched-mock behaviour). |
| 2026-11-24 | [Level 4] The provider timeout in the example settings is 1000 ms, not the spec's 200 ms. | Every existing component test runs under this setting and a cold first outbound call can take several hundred ms; the slow stub uses 1500 ms. | 200 ms (a flake risk across the whole suite). |
| 2026-11-24 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-24 | [Impl] A faulted call is logged by the server just after the abort, and a delayed call only when it has answered, so `verify` on a faulted stub needs the settle window (the pipeline path has it; a direct test uses 3 s) and a delayed stub the service gives up on cannot be verified. The example's `CreateUser_DependencyTooSlow` therefore has no `verify`. A fault entry needs no `statusCode`, so the checker's earlier rule that every `responses` entry has one was relaxed. Red proof: with the previous provider four of the five fault examples fail (the fifth already passed: it only needs a 5xx retry). Five sabotage proofs (no abort, content type always JSON, api.response unchecked, delay ignored, stub rules not run) each fail the tests. | The server writes its log after the response; the abort makes the response never complete in the normal way. | Verify before the call completes (unreliable) |

## Key Files

- `src/ConfIT/Model/HttpTestResponse.cs`
- `src/ConfIT/Runner/Mock/MockFault.cs`, `MockResponseRules.cs`, `FaultResponseProvider.cs`, `HttpMockServer.cs`
- `src/ConfIT/Variable/VariableInjector.cs`; `src/ConfIT/BaseTest.cs`
- `example/User.Api/Operation/Provider/JustAnotherServiceProvider.cs`, `JustAnotherServiceProviderSettings.cs`; `example/User.Api/Error/`
- `example/User.ComponentTests/TestCase/16-mock-faults.yaml`; `example/User.ComponentTests.AppLauncher/TestCase/05-mock-faults.yaml`
- `test/ConfIT.UnitTest/Server/Mock/MockStubResponseTests.cs`, `Pipeline/MockFieldsPipelineTests.cs`
- `tools/check-testcases.py`; docs `doc/mock-interactions.md`, `doc/test-file-format.md`; `CHANGELOG.md`, `CLAUDE.md`
