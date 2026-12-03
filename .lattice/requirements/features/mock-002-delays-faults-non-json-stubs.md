---
feature: Delays, Faults and Non-JSON Stubs
epic: Platform Play
status: approved
priority: P2
depends_on: [MOCK-001]
personas: [component-test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [MOCK-002] Delays, Faults and Non-JSON Stubs

## Problem Statement

Mock stubs answer instantly, with well-formed JSON, every time. A component test therefore cannot show how a service behaves when a dependency is slow, drops the connection or returns a broken response, or answers with plain text or XML instead of JSON. These are the failure modes real dependencies have, and the service's timeout, error-mapping and fallback code is exactly the code that goes untested. The stubs also force `Content-Type: application/json` on every response, so a non-JSON dependency cannot be simulated even by hand.

## User / Personas

**component-test-author** — a developer building a service that calls other services. Wants to prove that the service times out, maps errors and falls back correctly when a dependency is slow, broken or answers in an unexpected format, without standing up a misbehaving real dependency.

## Scope

**In scope:**
- `delayMs` on a mock response: the stub waits that many milliseconds before it answers
- `fault` on a mock response, with the values `emptyResponse` and `malformedChunk`: the call fails at the connection level instead of returning a normal response. WireMock.Net 2.8 has no connection-reset fault, and the documentation says so
- `bodyText` and `contentType` on a mock response: a text or XML stub body with its own content type. The JSON content type is applied only when a stub sets none of its own
- All of these also work on entries of a `responses` list (MOCK-001), so a sequence can be slow and then fast, or faulty and then healthy
- Mock-only fields (`delayMs`, `fault`, `contentType`) on `api.response` are rejected when the test file is hydrated, with an error that names the field
- Invalid values are rejected with a message that names the field: a negative or non-integer `delayMs`, an unsupported `fault`, `body` together with `bodyText`, and `fault` together with `body` or `bodyText`
- The example service's dependency provider gets a configurable timeout and 502 and 504 error mapping, so the examples can show the service coping

**Out of scope:**
- WireMock response templating. It would collide with ConfIT's own `{{...}}` injection into mock bodies, and is recorded in the roadmap's deferral log as a deferred sub-item.
- The connection-reset fault, which WireMock.Net 2.8 does not provide.
- Random or distribution-based delays, bandwidth throttling and chunked-dribble responses.
- Proxying a stub through to a real service, and binary stub bodies.
- Call counting and strict mode (MOCK-001), and sharing stubs between tests (Gap 9).

## Boundary Conditions

- `delayMs` is an integer of 0 or more, in milliseconds. `0`, or no `delayMs`, adds no delay. The delay runs from receiving the request until the response starts.
- A `fault` response has no status or body to return. It needs no `statusCode`, and combining `fault` with `body` or `bodyText` is rejected.
- A stub returns one body, so `body` and `bodyText` on the same stub is rejected.
- The JSON content type is applied only when a stub has neither a `contentType` nor a `Content-Type` entry in its `headers`. Existing JSON stubs behave exactly as today.
- `bodyText` is valid on both sides with different meanings: the stub's text body on a mock response, and the expected raw text on `api.response` once ASSERT-009 ships. Where ASSERT-009 is not delivered, `bodyText` on `api.response` is rejected like the other mock-only fields.
- `{{variable}}` injection applies to `bodyText` as to other mock bodies.
- Mock state resets before every test, so a delay or fault never leaks into the next test.

## Assumptions

- MOCK-001 is in place, so `responses` exists and a delay or fault can sit inside a sequence.
- Fault behaviour is consistent enough on macOS, Linux and Windows that the service's HTTP client reports a failed call rather than a normal response. The examples assert only the service's mapped outcome, not the exact exception.
- The example provider's timeout can be set through its settings, so a component test can use a short value.
- The out-of-process proof is the AppLauncher suite (the example service as a real process, plus WireMock). The integration suite has no mocks and must stay green after the provider change.

## Scenarios

### Scenario 1: Slow dependency exercises the service's timeout

A stub that answers late shows what the service does when a dependency does not answer in time.

**Acceptance Criteria:**
- Given a stub with `delayMs: 300`, when the service calls it, then the response reaches the service no sooner than 300 ms after the request
- Given the example provider's timeout set to 200 ms in the test settings and a stub with `delayMs: 1500`, when the API is called, then the API responds with its 504 error envelope
- Given a `responses` list whose first entry has `delayMs: 1500` and whose second has none, when a client with a 500 ms timeout calls the stub twice, then the first call times out and the second call receives the second entry's response

### Scenario 2: Faulty dependency exercises the service's error handling

A stub that breaks the connection or the response shows how the service maps a failed call.

**Acceptance Criteria:**
- Given a stub with `fault: emptyResponse`, when the service calls it, then the call fails at the connection level, and in the example the API responds with its 502 error envelope
- Given a stub with `fault: malformedChunk`, when the service calls it, then the call fails, and in the example the API responds with its 502 error envelope
- Given a `responses` list whose first entry has `fault: emptyResponse` and whose second is a normal 200, when the service calls the stub twice, then the first call fails and the second receives the 200

### Scenario 3: Stub answers with text or XML

A dependency that returns plain text or XML is simulated with its own content type, and JSON stubs stay as they are.

**Acceptance Criteria:**
- Given a stub with `bodyText: OK` and `contentType: text/plain`, when the service calls it, then the service receives `Content-Type: text/plain` and the body `OK`, not a JSON-encoded string
- Given a stub with XML in `bodyText` and `contentType: application/xml`, when the service calls it, then the service receives the XML text with `Content-Type: application/xml`
- Given a stub with a JSON `body` and no `contentType`, when the service calls it, then the response carries `Content-Type: application/json`, as today
- Given a stub whose `headers` set `Content-Type: text/csv` and that has no `contentType`, when the service calls it, then the response carries `text/csv` and the JSON content type is not applied
- Given the example service calling a stub that returns text where it expects JSON, when the API is called, then the API responds with its 502 error envelope
- Given `bodyText` containing `{{userId}}` and an earlier test that extracted `userId`, when the service calls the stub, then the text received contains the extracted value

### Scenario 4: Invalid or misplaced mock fields fail early

A field in the wrong place, or with an impossible value, is reported before any request is sent.

**Acceptance Criteria:**
- Given `api.response` carries any of `delayMs`, `fault` or `contentType`, when the test file is hydrated, then it fails with an error that names the test and the field and says the field applies to mock responses only, before any request is sent
- Given a stub with a negative or non-integer `delayMs`, when the test file is hydrated, then it fails with an error that names `delayMs` and the allowed values
- Given a stub with `fault: connectionReset`, when the test file is hydrated, then it fails with an error that names the value and lists the supported faults, `emptyResponse` and `malformedChunk`
- Given a stub that has `fault` together with `body` or `bodyText`, when the test file is hydrated, then it fails with an error that names both fields
- Given a stub that has both `body` and `bodyText`, when the test file is hydrated, then it fails with an error that names both fields

## Implementation Notes

1. Delays — `delayMs` on stubs and on sequence entries, enough to build a slow-then-fast sequence.
2. Faults — `emptyResponse` and `malformedChunk`, with the connection-reset limit documented.
3. Text and XML stubs — `bodyText`, `contentType`, and the JSON default only when no content type is set.
4. Early rejection — mock-only fields on `api.response` and invalid values, before any request.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged. `HttpMockServer` keeps its public constructor, `Initialize` and `Dispose`.
- `ResultMatcher.MatchResponseBody` and `MatchResult` keep their current public shape. Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API (overloads only).
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency; the engine is WireMock.Net 2.8.0, which offers only the two faults named here and no connection reset. The limit is documented.
- `delayMs`, `fault`, `bodyText` and `contentType` are optional. A test file that does not use them behaves exactly as it does today, and the JSON content-type default still applies to stubs that set no content type.
- WireMock response templating stays off. ConfIT's `{{...}}` injection is the only templating in mock bodies. The roadmap's deferral log records the templating flag as a deferred sub-item.
- Misplaced and invalid fields are rejected when the test file is hydrated, not when a request is sent.
- Example coverage: new numbered, block-style YAML cases in `example/User.ComponentTests/TestCase/` and in `example/User.ComponentTests.AppLauncher/TestCase/`, each registered in its csproj: a provider timeout, set in settings, gives the 504 envelope; a fault gives 502; a text stub gives 502; a slow-then-fast sequence. The example service's dependency provider gains a configurable timeout and 502 and 504 error mapping, an additive change. The integration suite has no mocks by design, so no new integration cases apply, but it must stay green after the provider change. No JSON, no new example test class, no existing expectation edited.
- Rejections and boundary values are proven in unit tests against a real WireMock server, not in the example suites, because the example suites must pass.
- `tools/check-testcases.py` accepts `delayMs`, `fault`, `contentType` and `bodyText` on mock responses, flags the mock-only fields on `api.response`, and reports 0 errors on all three example suites.
- Docs and skills are updated in the same change: `doc/mock-interactions.md` (fields table, the connection-reset limit, text and XML stubs), `doc/test-file-format.md`, the DSL section of CLAUDE.md, and the skills references that say stubs return JSON only.
- Defer rather than compromise if: fault behaviour differs by platform.

## Open Questions

- [x] Which fields are mock-only on `api.response`? Decision: `delayMs`, `fault` and `contentType`; `bodyText` is valid on both sides, as the stub's text body on a mock response and, once ASSERT-009 ships, as the expected raw text on `api.response`. Reason: ASSERT-009 gives `api.response.bodyText` a meaning of its own.
- [x] Can `fault` be combined with `body`, `bodyText` or `statusCode`? Decision: `fault` may not be combined with `body` or `bodyText`, and `statusCode` may be omitted. Reason: a faulted call has no status or body to return, and accepting them would create inert fields.
- [x] Can one stub set both `body` and `bodyText`? Decision: no; it is a definition error. Reason: a stub returns one body.
- [x] Is WireMock response templating included? Decision: no; it is a deferred sub-item recorded in the roadmap's deferral log. Reason: it collides with ConfIT's own `{{...}}` injection into mock bodies.
- [x] Does this spec narrow the epic table's summary, "Chaos / Fault Injection: delays, connection drops, partial responses"? Decision: yes. It delivers delays, an empty response and a malformed response chunk, and drops the connection reset. Reason: WireMock.Net 2.8 has no connection-reset fault, and the roadmap names the two it does have.

## Links

- Design: [mock-002-delays-faults-non-json-stubs.md](../../context/mock-002-delays-faults-non-json-stubs.md)
- Design override: faults are implemented by this library's own provider (`HttpContext.Abort()`), not WireMock's `FaultType`: verified against the real 2.8.0 engine, its built-in `EMPTY_RESPONSE` answers a normal 200 with an empty body and `MALFORMED_RESPONSE_CHUNK` a 200 with garbage, so neither fails "at the connection level" as the acceptance criteria require. Names, DSL and behaviour are the spec's; the "no connection reset" limit stands.
- Design override: mock-only fields on `api.response` are rejected when the test starts (before the plan, the mocks and the request), not when the file loads, so a bad definition fails its own test.
- Design override: the example provider's timeout in test settings is 1000 ms, not 200 ms (a cold first outbound call can take several hundred ms and every existing test runs under the setting); the slow stub uses `delayMs: 1500`.
- Design alignment: otherwise L4 is consistent with this spec; the spec's Technical Constraint that the engine "offers only the two faults named here" is superseded by the first override above.
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 14 (MOCK-002)
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 8 (sequenced responses, delays, faults)
- Depends on: [MOCK-001 Call Verification and Response Sequencing](mock-001-call-verification-and-sequencing.md) (cross-epic: Reduce Team Friction) — the `responses` list this feature extends
- Builds on (shipped): [Mock Interactions](../../../doc/mock-interactions.md) — the stub model and the always-JSON response this feature relaxes
- Related: [ASSERT-009 Non-JSON Response Bodies](assert-009-non-json-response-bodies.md) — the `api.response.bodyText` that shares the key name
- Epic index: [platform-play.md](../epics/platform-play.md)
