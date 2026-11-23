---
feature: Response Header Assertions
requirement_doc: .lattice/requirements/features/assert-006-response-header-assertions.md
created: 2026-11-23
status: complete
---

# ASSERT-006 — Response Header Assertions

> Every header listed in `api.response.headers` is now compared with the response, and `matcher.headers.pattern` / `matcher.headers.semantic` validate header values by shape. Header failures join the single failure list from FIX-003.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 5, response document in §3.3. Architecture rules: `Matching` depends on `Model` and `Reporting` only; `BaseTest.RunTest` stays a coordinator and `ResponseVerifier` is the one verification path.

## Design: Level 1 -- Capabilities

Taken from [assert-006-response-header-assertions.md](../requirements/features/assert-006-response-header-assertions.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `HeaderMatcher` | new, public | `src/ConfIT/Model/HeaderMatcher.cs` | The `matcher.headers` block: `Pattern` and `Semantic` dictionaries keyed by header name | sibling of `Matcher`'s `Pattern` / `Semantic` |
| `Matcher.Headers` | modified | `src/ConfIT/Model/Matcher.cs` | Carries the `HeaderMatcher` | existing `Matcher` |
| `ResponseHeaders` | new, internal | `src/ConfIT/Model/ResponseHeaders.cs` | A case-insensitive view of the response's headers, response and content headers together, every value kept | the header loop in `VariableExtractor` (which keeps its own lower-cased first-value shape) |
| `HeaderVerifier` | new, internal | `src/ConfIT/Matching/HeaderVerifier.cs` | Compares the expected headers and the header rules with the actual headers and returns failure texts | `ResultMatcher` / `BodyPresence` (same job for the body) |
| `SemanticMatcher.CheckValue` | modified | `src/ConfIT/Matching/SemanticMatcher.cs` | Runs one named matcher against one value, with the built-in and custom registry | `Evaluate`, refactored to share the lookup |
| `ResponseVerifier` | modified | `src/ConfIT/Matching/ResponseVerifier.cs` | Takes the actual status, body and headers and the expected `HttpTestResponse`; adds header failures after the status and before the body | FIX-003's seam |
| `BaseTest.Verify` | modified | `src/ConfIT/BaseTest.cs` | Builds `ResponseHeaders` from the response and passes the expected response; `RunTest` also validates `matcher.headers.semantic` names before the request | existing |
| Example service | modified | `example/User.Api/Controller/UserController.cs` | `POST /api/user` answers `201 Created` with a `Location` header (same body) | existing endpoint |
| Checker | modified | `tools/check-testcases.py` | Validates `matcher.headers` (keys, regex, matcher names) and header value types | `check_matchers` |

Challenged and rejected: a second header-only matcher registry (the spec requires one registry); a header diff formatter (each failure is one line); making `HeaderMatcher` internal (it is a deserialized DSL block, like `Matcher`).

```mermaid
graph TD
    BaseTest --> ResponseVerifier
    ResponseVerifier --> HeaderVerifier
    ResponseVerifier --> ResultMatcher
    HeaderVerifier --> SemanticMatcher
    HeaderVerifier --> ResponseHeaders
    HeaderVerifier --> Model[Model: HeaderMatcher, HttpTestResponse]
```

## Design: Level 3 -- Interactions

```mermaid
sequenceDiagram
    participant V as BaseTest.Verify
    participant RV as ResponseVerifier
    participant HV as HeaderVerifier
    participant RM as ResultMatcher
    V->>V: ResponseHeaders.From(response)
    V->>RV: actual status, body, headers; expected HttpTestResponse; custom matchers
    RV->>RV: status failure, if any
    RV->>HV: expected headers, matcher.headers, actual headers
    HV-->>RV: header failures
    RV->>RM: MatchResponseBody(actual body, expected body, matcher)
    RM-->>RV: body failures
    RV-->>V: status, header, body failures in that order
```

Rules:
1. **Which headers are checked**: those in `api.response.headers`, plus those named under `matcher.headers.pattern` / `.semantic`. A test with neither checks no header.
2. **Names** compare case-insensitively against response and content headers together (`Content-Type`, `Content-Length` are content headers in .NET). A header with several values is the values joined with `", "`, in the order received.
3. **Exact value**: ordinal comparison of the injected expected value with the joined actual value. **Exception**: for `Content-Type`, an expectation without a `;` compares the media type only (before the first `;`, trimmed, case-insensitive); one with parameters compares the full value.
4. **Null expectation** (`~` / `null`): the header must be absent.
5. **A header named in a pattern or semantic rule** is validated by that rule alone; its exact comparison is skipped. A rule for a header the response does not carry fails as missing.
6. **A rule never fails by itself when nothing is listed**: only listed headers and rules produce failures; framework headers (`Date`, `Server`) are never compared unless listed.
7. **Report order**: status, then header failures in the order listed (exact expectations first, then pattern rules, then semantic rules, each in definition order), then body failures.
8. **Definition errors** (unknown semantic matcher name for a header, bad spec) throw before the request, from `SemanticMatcher.ValidateSpecs`, exactly as body semantic specs do. An invalid regex throws out of verification, as for body patterns.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;

public class HeaderMatcher                               // new
{
    public Dictionary<string, string>? Pattern  { get; set; }   // header name -> regular expression
    public Dictionary<string, string>? Semantic { get; set; }   // header name -> matcher spec, e.g. isUuid, hasLength(36)
}

public class Matcher { public HeaderMatcher? Headers { get; set; } /* + existing members */ }

internal sealed class ResponseHeaders                    // new
{
    internal static ResponseHeaders From(HttpResponseMessage response);   // response.Headers + response.Content.Headers
    internal static ResponseHeaders Empty { get; }
    internal bool TryGetJoined(string name, out string value);            // values joined with ", "; case-insensitive name
}

namespace ConfIT.Matching;

internal static class HeaderVerifier
{
    /// <returns>Every header failure, in report order; empty when nothing listed is wrong.</returns>
    internal static IReadOnlyList<string> Verify(
        IReadOnlyDictionary<string, string?>? expected,      // api.response.headers (value null = must be absent)
        HeaderMatcher? rules,
        ResponseHeaders actual,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers);
}

public static class SemanticMatcher
{
    /// <returns>The failure reason, or null when the value satisfies the matcher.</returns>
    internal static string? CheckValue(JToken value, string matcherSpec, string fieldName,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers);
}

internal static class ResponseVerifier
{
    internal static IReadOnlyList<string> Verify(
        int actualStatusCode, JToken actualBody, ResponseHeaders actualHeaders,
        HttpTestResponse expected,
        IReadOnlyDictionary<string, SemanticMatcherFunc>? customMatchers);   // replaces the six-parameter form
}
```

Failure texts (what the tests pin):
- `Header 'Location': expected '/api/user/42', but the response had '/api/other'`
- `Header 'Location': expected '/api/user/42', but the response did not carry this header`
- `Header 'X-Powered-By': expected it to be absent, but the response had 'ASP.NET'`
- `Header 'Content-Type': expected media type 'text/plain', but the response had 'application/json'` (parameters on the expectation: `expected 'application/json; charset=utf-8', but the response had '...'`)
- `Header 'Location' [pattern ^/api/user/\d+$]: value '/api/other' does not match`; `Header 'Location' [pattern ...]: the header was missing from the response`
- `Header 'X-Request-Id' [isUuid]: <matcher reason>`; `Header 'X-Request-Id' [isUuid]: the header was missing from the response`

Example service: `POST /api/user` returns `Created("/api/user/{id}", result)` — status and body unchanged, `Location: /api/user/{id}` added.

Checker: `matcher.headers` must be a mapping whose keys are `pattern` and/or `semantic` (anything else is an error), each a mapping of header name to a string; patterns must compile; semantic names must be built-in or registered; `api.response.headers` values must be strings or null.

Every Level 3 interaction maps to a Level 4 interface; each is owned by one Level 2 component.

## Design Summary

**Components and locations:** `Model/HeaderMatcher.cs`, `Model/ResponseHeaders.cs` (internal), `Matching/HeaderVerifier.cs` (internal), `SemanticMatcher.CheckValue`, `ResponseVerifier` (new signature), `BaseTest.Verify`/`RunTest`, the example `UserController.Create`, `tools/check-testcases.py`.

**Key contracts:** the DSL keys `matcher.headers.pattern` and `matcher.headers.semantic`; the failure texts above; report order status → headers → body; `Content-Type` media-type rule; null = absent.

**Architectural constraints:** one regex path and one semantic registry; `Matching` depends on `Model` only; `BaseTest.Verify` signature unchanged; `extract` keeps lower-cased first-value semantics.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with requirement spec — no overrides.

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec; the user delegated decisions, so the run policy stands in for the gates. | Run policy and the user's instruction to proceed unattended. | — |
| 2026-11-23 | [Level 2] `ResponseHeaders` is an internal type in `Model/`, not the response document RD of roadmap §3.3. | RD (`{body, headers, statusCode}` shared by `extract`, header checks and `matcher.assert`) is ASSERT-008's seam; building it now would be speculative. This type is what RD's `headers` member will be built from, so ASSERT-008 can wrap it. | Extract RD now (touches `VariableExtractor` for no ASSERT-006 behaviour). |
| 2026-11-23 | [Level 2] `ResponseVerifier.Verify` takes the expected `HttpTestResponse` instead of unpacking status, body, matcher into parameters. | The FIX-003 review flagged six parameters; headers would make eight. `Matching` already depends on `Model`. Existing `ResponseVerifierTests` are updated for the new call shape (an internal API; every assertion is kept). | Eight parameters (the smell the review named). |
| 2026-11-23 | [Level 3] Report order is status, then headers, then body. | Header failures are one line each and describe the response envelope; the body diff can be long, so putting headers before it keeps them visible. | Headers last (buried under a body diff). |
| 2026-11-23 | [Level 3] A header listed with an exact value and also under a pattern or semantic rule is validated by the rule alone (the spec's decision), compared case-insensitively on the name. | Spec Open Question; mirrors how a body field claimed by `pattern` or `semantic` leaves the exact comparison. | Apply both (double report). |
| 2026-11-23 | [Level 3] `Content-Type` media-type comparison is case-insensitive; every other value comparison is ordinal. | Media types are case-insensitive by definition (RFC 9110); the spec makes other value comparisons exact ("compared exactly as received"). | Exact for everything (a `Content-Type: Application/JSON` expectation fails against a correct response). |
| 2026-11-23 | [Level 4] `HeaderMatcher` is public, with `Pattern` and `Semantic` only. | It is a deserialized DSL block like `Matcher`; operator assertions are ASSERT-008's `matcher.assert` over `$.headers`, so no operator keys here. | Add `ignore` (nothing to ignore: unlisted headers are never compared). |
| 2026-11-23 | [Level 4] `POST /api/user` returns `Created("/api/user/{id}", result)`. | The roadmap plans the additive change; body and status are unchanged, and the Location points at an endpoint that exists (`GET /api/user/{id}`), so the extract-then-GET example proves the header is real. | A new endpoint (no need). |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Implementation] `ResponseVerifier.Verify` takes an `ActualResponse` record (status, body, headers), the expected body on its own, the expected `HttpTestResponse` and the custom matchers. | A first version read the body from the expected response and dropped `BaseTest.Verify`'s `expectedResponseBody` parameter, which a subclass override may change before calling `base`; the body is therefore passed separately. The record keeps the count at four parameters. | Eight positional parameters; reading the body from `testApi.Response` (silently ignores an overriding subclass). |
| 2026-11-23 | [Implementation] Header values reach semantic matchers as text, whatever they look like; numeric matchers do not apply (documented, and a test pins the failure message). | Typing by guess (`5` → number) would make `hasLength` and `isUuid` fail on numeric-looking text; the operator assertions that fit numbers are ASSERT-008's `matcher.assert`. | Guess the type. |
| 2026-11-23 | [Implementation] Proof beyond a green run: (1) with the example's Location pattern changed to `^/wrong$`, the component suite fails with `Header 'Location' [pattern ^/wrong$]: value '/api/user/9' does not match`; (2) the integration file `12-response-headers.yaml` ran with no project-file entry, copied by the TOOL-008 targets; (3) the checker rejects an unknown `matcher.headers` key, an invalid regex, an unknown matcher and a non-text header value. | Acceptance evidence. | — |
| 2026-11-23 | [Implementation] Gate on the finished tree: 7 stages passed — unit 543 on both frameworks (baseline 501), component 35, applauncher 7, integration 44 + rerun pass, pack. | — | — |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- One regex handling and one semantic-matcher registry; no header-only registry.
- `api.response.headers` becoming enforced is a deliberate behaviour change, recorded in the CHANGELOG; no existing example lists headers.
- Negative paths are proven in the pipeline harness, not the example suites.

## Key Files

- `src/ConfIT/Model/HeaderMatcher.cs`, `Model/ResponseHeaders.cs`, `Model/Matcher.cs`
- `src/ConfIT/Matching/HeaderVerifier.cs`, `ResponseVerifier.cs`, `SemanticMatcher.cs`; `src/ConfIT/BaseTest.cs`
- `example/User.Api/Controller/UserController.cs`; `example/User.ComponentTests/TestCase/09-response-headers.yaml`, `example/User.IntegrationTests/TestCase/12-response-headers.yaml`
- `tools/check-testcases.py`; docs `doc/test-file-format.md`, `doc/matchers-and-patterns.md`, `doc/failure-output.md`; `CHANGELOG.md`, `CLAUDE.md`
