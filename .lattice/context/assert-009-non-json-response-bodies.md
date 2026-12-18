---
feature: Non-JSON Response Bodies
requirement_doc: .lattice/requirements/features/assert-009-non-json-response-bodies.md
created: 2026-11-23
status: complete
---

# ASSERT-009 — Non-JSON Response Bodies

> The response body kind follows `Content-Type`: JSON, XML (converted to JSON) or text. `$.bodyText` holds the raw text for every kind, `api.response.bodyText` is an exact match against it, and a body that contradicts its label fails with a message that names the content type and shows the start of the body.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 8, response handling §3.2. Architecture rules: the reader (`Runner/Http`) annotates the token it returns; `Matching` reads the annotation before any clone.

## Design: Level 1 -- Capabilities

Taken from [assert-009-non-json-response-bodies.md](../requirements/features/assert-009-non-json-response-bodies.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `ResponseBodyKind` | modified | `Model/ResponseBodyKind.cs` | Adds `Text` and `Xml`; `NotJson` now means a body that contradicts its declared JSON or XML type | FIX-002's annotation |
| `ResponseBodyReader` | modified | `Runner/Http/ResponseBodyReader.cs` | Classifies by `Content-Type`, parses accordingly, converts XML, annotates every token with kind, content type and raw text | the JSON-or-raw-text reader |
| `XmlBodyConverter` | new, internal | `Runner/Http/XmlBodyConverter.cs` | Raw XML → JSON object with the documented single/repeated rule; DTDs prohibited | `JsonConvert` XNode support (already referenced) |
| `BodyPresence` | modified | `Matching/BodyPresence.cs` | Per-kind rules: text and XML with an omitted body are not compared exactly; text equals an expected JSON string; text against any other expected JSON fails with a clear message; malformed XML has its own wording | existing rules |
| `ResultMatcher` | modified | `Matching/ResultMatcher.cs` | For an uncompared (omitted) text/XML body, the expected clone is the actual clone, so `semantic` and `assert` claiming still run | existing clone step |
| `HttpTestResponse.BodyText` | modified | `Model/HttpTestResponse.cs` | `api.response.bodyText`, an exact raw-text expectation | sibling of `Body` |
| `ActualResponse.BodyText`, `ResponseDocument` | modified | `Matching/ResponseVerifier.cs`, `Model/ResponseDocument.cs` | The raw text travels with the actual response (read from the annotation before any clone) and is the document's `bodyText` | ASSERT-008's document |
| `ResponseVerifier` | modified | `Matching/ResponseVerifier.cs` | `bodyText` check after assertions, before the body; both failures reported when both are given | existing |
| `VariableInjector`, `VariableExtractor` | modified | `Variable/` | Inject `bodyText`; `extract` reads `$.bodyText` | existing |
| `BaseTest.SaveApiResponse` | modified | `BaseTest.cs` | `.txt` for text, `.xml` for XML, `.json` as before; same signature | existing virtual |
| Example service | modified | `example/User.Api/Controller/SomeMoreExamplesController.cs` | Static text, XML and XML-list endpoints | existing examples controller |
| Checker | modified | `tools/check-testcases.py` | `bodyText` must be text; no missing-body warning when it is given | FIX-002's rule |

Challenged and rejected: XPath (out of scope; converted JSON is the approved design); a new annotation record (the existing one carries kind, content type and raw text already); a separate text matcher family (ASSERT-008's operators on `$.bodyText` cover contains/matches).

## Design: Level 3 -- Interactions

Reading (`ResponseBodyReader.Read`), by the media type of `Content-Type`, ignoring parameters and case:

| Media type | Body kind | Token |
|---|---|---|
| empty or whitespace body, any type | `Empty` | JSON null |
| `application/json`, `*/*+json` | `Json` if it parses, else `NotJson` | parsed / raw text string |
| `application/xml`, `text/xml`, `*/*+xml` | `Xml` if well-formed, else `NotJson` | converted object / raw text string |
| any other `text/*` | `Text` | raw text string |
| missing or any other type | `Json` if it parses as JSON, else `Text` | parsed / raw text string |

Rules:
1. **Raw text** is always kept on the annotation (and so on `$.bodyText`), for every kind.
2. **Verification** order: status, headers, assertions, `bodyText`, body. `body` and `bodyText` are independent and both reported.
3. **Body against expectation** (`BodyPresence`):
   - Expected omitted or null: `Empty`, literal `null` → pass; `Text` and `Xml` → not compared (the check is `bodyText` or `matcher.assert`); `Json`, `NotJson` → "expected an empty body" as FIX-002 says.
   - Expected given: `Empty` → "response body was empty"; `NotJson` → "response body is not JSON (content type …)" or "is not valid XML" with the excerpt; `Text` with an expected JSON string → compared as strings by the normal diff; `Text` with any other expected JSON → a failure containing `response body is not JSON (content type: …)` and `a JSON body was expected, but the response was text`; `Xml` and `Json` → the structural diff (XML on its converted object).
4. **XML conversion**: the root element is the single key of the object; an element with child elements is an object, a leaf is its text (always a string), attributes are `@name`, mixed text is `#text`, an element that repeats under one parent is an array and a single occurrence is an object. DTD processing is prohibited (a document with a DOCTYPE is malformed here).
5. **Saving**: `Text` → `<test>.txt`, `Xml` → `<test>.xml` with the raw text, `Json` as today, `Empty` nothing.
6. **`ITestProcessor.After`, `Log`, `Verify`** keep receiving a JSON token: a string for text, the converted object for XML.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Model;
internal enum ResponseBodyKind { Empty, Json, Text, Xml, NotJson }
public class HttpTestResponse { public string? BodyText { get; set; } /* + existing */ }

namespace ConfIT.Runner.Http;
internal static class XmlBodyConverter
{
    /// <exception cref="System.Xml.XmlException">the text is not well-formed XML, or contains a DOCTYPE</exception>
    internal static JObject ToJson(string xml);
}

namespace ConfIT.Matching;
internal sealed record ActualResponse(int StatusCode, JToken Body, ResponseHeaders Headers, string BodyText);

// ResponseDocument.Create(int statusCode, JToken body, ResponseHeaders headers, string bodyText)  -> { body, bodyText, headers, statusCode }
```

`suite` YAML:

```yaml
response:
  statusCode: 200
  bodyText: OK                       # the raw text, exact: whitespace and line endings count
  body: OK                           # a text body is a string at $.body
  matcher:
    assert:
      - path: $.bodyText
        contains: OK
  extract:
    msg: $.body                      # or $.bodyText
```

Failure texts: `Response bodyText mismatch:` block with `expected:` / `actual:` lines; the existing body messages as described above.

Every Level 3 interaction maps to a Level 4 interface; each is owned by one Level 2 component.

## Design Summary

**Components and locations:** `ResponseBodyKind` (+Text, +Xml), `ResponseBodyReader` (classification), `XmlBodyConverter`, `BodyPresence` and `ResultMatcher` (per-kind rules), `HttpTestResponse.BodyText`, `ActualResponse`/`ResponseDocument` (`bodyText`), `ResponseVerifier`, `VariableInjector`/`VariableExtractor`, `BaseTest.SaveApiResponse`, example endpoints, checker.

**Key contracts:** the classification table; the raw text on every kind; the omitted-body rule per kind; XML conversion rule; file extensions.

**Architectural constraints:** public signatures unchanged (`MatchResponseBody`, `MatchResult`, `SaveApiResponse`, `ITestProcessor.After`); no new package; JSON suites behave as before.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with requirement spec — no overrides.

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec; the user delegated decisions. | Run policy. | — |
| 2026-11-23 | [Level 2] `NotJson` stays and now means "contradicts its declared JSON or XML type"; `Text` and `Xml` are new. | The FIX-002 `BodyPresence` unit tests describe exactly that case and keep their meaning untouched; a missing or unknown content type with unparseable content is text (the spec's rule), so it never becomes `NotJson`. | Rename `NotJson` (edits ten unrelated tests). |
| 2026-11-23 | [Level 3] A JSON body served as `text/*` is text, not JSON. | The spec's rule and compatibility note: the kind follows `Content-Type`. Suites that depended on `text/plain` JSON bodies must state `bodyText`, or correct the service's label. | Parse any `text/*` body that looks like JSON (keeps old behaviour, contradicts the spec). |
| 2026-11-23 | [Level 3] Existing tests whose old expectation the spec reverses are edited, not kept: the reader tests that expect `text/html` non-JSON content to be `NotJson` (now `Text`), and `Execute_TextResponseAndJsonStringExpected_StillFails` (text `OK` against `body: OK` now passes by the spec's first scenario). Logged for the user. | They pin FIX-002's provisional behaviour for a case ASSERT-009 defines differently; keeping them would contradict acceptance criteria. Their protective intent lives on in new tests (malformed JSON-labelled bodies, text against a JSON object). | Leave them failing (blocked feature). |
| 2026-11-23 | [Level 3] An uncompared (omitted-body) text or XML response substitutes a clone of the actual for the expected body inside `MatchResponseBody`. | `semantic` and `assert` claiming must still run on such a response; an early "pass" would skip them. | Return `Ok` early (skips matchers). |
| 2026-11-23 | [Level 3] XML leaf values are strings; DTDs are prohibited; attributes are `@name`. | Newtonsoft's documented conversion is the one rule the spec wants documented; DTD prohibition removes the entity-expansion and external-entity risks, and a DOCTYPE fails as malformed. | Infer numbers/booleans (guesses); allow DTDs (attack surface). |
| 2026-11-23 | [Level 4] `ActualResponse` carries `BodyText`, read from the annotation in `BaseTest.Verify` before any clone. | `DeepClone` drops annotations; the document and the `bodyText` check need the raw text. | Re-serialize the token (changes whitespace; wrong for `bodyText`). |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Implementation] An omitted `body` on a text or XML response is "not compared exactly" only when the test states the text (`bodyText`, `matcher.assert` or `matcher.semantic`); otherwise the FIX-002 default, "expected an empty body", stays. **Narrower than the spec's literal text.** | The spec says an omitted body on text/XML means "the check is whatever bodyText or assert states". Taken literally, a 200 response that carries an HTML page passes a test that states nothing about it, which silently weakens FIX-002's guard (and `Execute_HtmlResponseAndOmittedBody_FailsWithExpectedAnEmptyBody`). Every scenario in the spec states something, so all of them hold; only the stated-nothing case differs. | Literal reading (vacuous passes); edit the FIX-002 test. |
| 2026-11-23 | [Implementation] Three existing tests were edited because the spec reverses their expectation: the reader theory for `text/html` content (now `Text`, was `NotJson`), the reader unknown-charset case with `text/plain` (now `Text`), and the pipeline test `Execute_TextResponseAndJsonStringExpected` (a text body `OK` against `body: OK` now passes: spec scenario 1). Each keeps its name's subject and states the new contract; the old protective intent is covered by new tests for bodies that contradict their label. | Acceptance criteria of the spec supersede FIX-002's provisional behaviour. Listed in `decisions-for-review.md`. | Keep them failing. |
| 2026-11-23 | [Implementation] `text/json` and any other `text/*` is text, as the spec says, even if it is JSON. | The kind follows the label. | Special-casing `text/json`. |
| 2026-11-23 | [Implementation] Gate on the finished tree: unit 786 on both frameworks (baseline 730), component 47, applauncher 7, integration 56 + rerun pass, pack. The example suites (real services) pass unchanged, so no existing JSON endpoint was mislabelled. | — | — |
| 2026-12-12 | [Review fix] `text/json` is JSON, and a `text/*` body that is a JSON object or array is JSON; a `text/*` scalar (`42`, `true`) stays text. **Reverses the two entries above that make every `text/*` body text.** | Services label JSON `text/plain` or `text/html` far more often than they send text that happens to be an object, and making those text broke suites that read such bodies at `$.body`. A bare scalar under a text label is more likely real text, so it stays text. Recorded in CHANGELOG and `doc/upgrading.md`. | Keep the label rule (breaks those suites); parse any JSON-looking text (turns `42` into a number). |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- A JSON response with a JSON, `+json`, missing or unknown content type behaves exactly as before.
- Passing runs print and save what they did, except text and XML now save as `.txt` and `.xml`.

## Key Files

- `src/ConfIT/Model/ResponseBodyKind.cs`, `HttpTestResponse.cs`, `ResponseDocument.cs`; `src/ConfIT/Runner/Http/ResponseBodyReader.cs`, `XmlBodyConverter.cs`
- `src/ConfIT/Matching/BodyPresence.cs`, `ResultMatcher.cs`, `ResponseVerifier.cs`; `src/ConfIT/BaseTest.cs`; `src/ConfIT/Variable/VariableInjector.cs`, `VariableExtractor.cs`
- `example/User.Api/Controller/SomeMoreExamplesController.cs`; `example/User.ComponentTests/TestCase/12-non-json-bodies.yaml`, `example/User.IntegrationTests/TestCase/15-non-json-bodies.yaml`
- `tools/check-testcases.py`; docs `doc/test-file-format.md`, `doc/matchers-and-patterns.md`, `doc/failure-output.md`; `CHANGELOG.md`, `CLAUDE.md`
