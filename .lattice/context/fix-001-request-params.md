---
feature: FIX-001 Send api.request.params as the URL query string
requirement_doc: null
created: 2026-11-23
status: complete
---

# FIX-001 — Send `api.request.params` as the URL query string

> `TestHttpClient.Execute` built every request from `path` alone, so `api.request.params` was injected with variables and then dropped. It is now percent-encoded and appended to the request URI.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 1 (bug flow, §3.7). No spec file — FIX items use this context doc.

## Bug Contract

- **Observed:** a test with `params: { page: "2" }` on path `/api/users` sends `/api/users`. `HttpTestRequest.Params` has two consumers only: `VariableInjector` (injects `{{var}}`) and `HttpMockServer.SetUpMock` (matches the service's *outbound* call on a mock interaction). Nothing on the request side reads it. The DSL docs list `params` as supported.
- **Expected:** the params reach the service as the query string.
- **Reproduction:** a stub `HttpMessageHandler` capturing `RequestUri` (unit), then a real controller reading the query (example suites, in-process and out-of-process).
- **Root cause:** `new HttpRequestMessage(method, testApi.Request.Path)` in `TestHttpClient.Execute`. A model field with no consuming call site — the "inert DTO field" pattern from operational-learnings (Quality Signals).
- **C (bug condition):** `api.request.params` has at least one entry.
- **P (postcondition):** the request URI is `path` plus the params, every key and value percent-encoded, joined with `?` (no query yet) or `&` (query already in `path`); a key present in both `path`'s query and `params` is sent once, with the `params` value.
- **Preserved:** null or empty `params` leave the URI byte-identical; a query in `path` with no params is untouched; mock-side `params` matching; headers, body and method handling; the public API of `TestHttpClient`.

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | Fix in a private URI builder inside `TestHttpClient` (`BuildRequestUri`, plus `SplitQuery`, `DecodedKey`, `Encode`), called from `Execute`. No model change, no public API change. | The URI must be composed at execution time: params still hold `{{var}}` placeholders until `VariableInjector` runs, and `ITestProcessor.Before` may edit them. The plan fixes this location. | Compose at hydration in `TestCaseResolver` (runs before injection — would encode the placeholders). `QueryHelpers.AddQueryString` (pulls ASP.NET Core into the HTTP client and does not de-duplicate keys). `HttpUtility.ParseQueryString` + `ToString()` (re-encodes the author's own query and writes `+` for a space). |
| 2026-11-23 | Encode keys and values with `Uri.EscapeDataString`. Only RFC 3986 unreserved characters stay literal; space becomes `%20`, `+` becomes `%2B`, non-ASCII is UTF-8 percent-encoded. | Trust boundary: params values can carry data extracted from earlier responses (`{{var}}`). Encoding for the URL context keeps `&`, `=` and `#` from ending a parameter or adding another (parameter injection). `%20` is decoded as a space by every server; `+` is not. | `WebUtility.UrlEncode` (space as `+`, decoded differently by servers). `Uri.EscapeUriString` (obsolete; leaves reserved characters). A custom allowlist (more code, same result). |
| 2026-11-23 | Values are plain text: never pre-encoded by the author, and `%` is encoded (`50%` is sent as `50%25`). | One rule, no ambiguity, no double-decoding. A literal `%40` is expressible. | Detect already-encoded values and leave them (ambiguous; the author cannot send a literal `%`). |
| 2026-11-23 | Merge: the query already in `path` is kept verbatim, except pairs whose percent-decoded key is also in `params` (all occurrences are dropped); the params pairs follow, in declaration order. Key comparison is ordinal. | Satisfies "`params` wins, no duplicate key sent". Keeping the author's own pairs untouched avoids re-encoding what they wrote. Query keys are case-sensitive on the wire, matching the dictionary's own comparer. | Case-insensitive compare (ASP.NET binds case-insensitively, but the wire does not). Keep both and let the server pick (a duplicate key is the bug the AC forbids). Re-encode the whole query (changes bytes the author wrote). |
| 2026-11-23 | A null or empty param value sends the key with no value (`flag=`). | A key the author declared is a key they mean to send; leaving a parameter out is expressed by leaving the key out. Sending `flag=` is the only way to test an empty-valued parameter. Nothing relied on the old behaviour (params were dropped). | Skip empty values the way `AddHeaders` skips empty headers (removes the ability to test an empty value). Throw (a YAML `key:` with no value would break a suite). **Flagged to the orchestrator as a DSL call outside the plan's ACs — low-risk and reversible, confirm.** |
| 2026-11-23 | Out of scope: a `#fragment` in `path` (HttpClient never sends fragments), a null `path` (required by the DSL; `check-testcases.py` already errors on it), and encoding of `{{var}}` injected into `path` itself. | Bug-fix guardrail: no defensive handling for inputs outside C. The path-injection point is pre-existing and unchanged by this fix. | Handle fragments by splitting at `#` (extra code for an input no server receives). |
| 2026-11-23 | Tests first: 30 unit cases in `HttpClientTests.QueryParamTests` (25 red before the fix; 5 preservation cases — null and empty params, and the POST body — green before and after). | `Method_Condition_ExpectedOutcome`, Given/When/Then. Wire-format and round-trip assertions go through a captured request and `HttpUtility.ParseQueryString`, so a wrong encoding fails against an independent decoder. The append test is a Theory over every supported method, so it cannot duplicate a per-method twin. | Moq `Verify` on `RequestUri.ToString()` (unescapes `%20`, so it would hide encoding bugs). One test asserting both the query and the body (two behaviours in one name). |
| 2026-11-23 | Example service: additive `GET /api/user/search?email=&minAge=` (`UserSearchQuery`, `UserSearchQueryHandler`, one controller action). The 404 description echoes the email and, when given, the minimum age. | The 404 test cannot pass vacuously: with `params` dropped the description reads `...email : ` and the body diff fails. The literal `search` segment outranks `{email}` in routing, and `{id:int}` is unchanged — `GetUserByEmail` and `GetUserById` stay green. `[Required]` mirrors the sibling actions but, as there, is not enforced (the API suppresses automatic model-state 400s). | A 400 for a missing email (new untested behaviour in an additive-only change). |
| 2026-11-23 | Example files `06-query-params.yaml` (component) and `09-query-params.yaml` (integration). Each creates its own user (`query-params@test.com`), searches for it by `params`, proves a 404 when `minAge` excludes it, and proves `params` overrides a key already in `path`. The create step's id is extracted and asserted on the search result. | Component and integration together prove params reach a real controller in-process and out of process. `minAge: 18` unquoted works — Json.NET converts the YAML integer to the string the model needs. | Reusing `test@test.com` from `01-user-lifecycle.yaml` (cross-file state; brittle). |
| 2026-11-23 | The example-level red runs (component and integration) reverted only `TestHttpClient.cs` from a file backup (`git checkout HEAD -- <file>`, restored by copy and verified with `diff`), not `git stash`. | The stash stack is shared with other worktrees; a file copy has no shared state. | `git stash push -- <file>` with a tagged entry. |
| 2026-11-23 | Review round — confirmed by the orchestrator: a null or empty param value sends `key=`. Behaviour kept; stated in the docs and in the CHANGELOG **Behaviour change** note. | An empty query value is meaningful in HTTP, and this lets a test send one deliberately. Answers the open question raised with the earlier decision. | Omit the key (rejected, as before). |
| 2026-11-23 | Review round — +4 unit cases: a key-only pair in the path query (`?flag`) is kept when `params` adds another key and replaced when `params` has the same key; keys are compared exactly, so `Status` and `status` are both sent; a CR/LF in a value is sent as `%0D%0A`. | The first two cover the `separator < 0` branch of `DecodedKey`, which no earlier test reached: with the branch removed they fail with `ArgumentOutOfRangeException` (length `-1`) and the other 32 cases stay green. The case rule is documented behaviour and needs a pin. CR/LF is the header-injection input for URL construction. | Leave the branch to the example suites (they never send a key-only pair). Document the case rule without a test. |
| 2026-11-23 | Review round — both example suites gain `GetUserById_ForQueryParams` (reads the user back by id and extracts the stored email) and `SearchUser_ByInjectedEmail` (`params: { email: "{{queryParamsEmail}}" }`). | Proves a variable injected into `params` reaches a real controller, in-process and out of process: four tests per example suite fail with the library fix reverted. The value comes from a server response, not from a literal typed into the file. | Extract the email from the search response (it would be the literal that was just sent, so it proves nothing). |
| 2026-11-23 | Review round — the docs now state the limits recorded as out of scope above: `{{var}}` injected into `path` is not percent-encoded (only `api.request.params` is), keys are compared exactly, a `#` in `path` ends the request target so params after it are not sent, and URL-encoding does not apply to a mock interaction's `params`. The CHANGELOG entry drops the internal ID. | Authors should not discover these limits from a failing request. No other CHANGELOG entry carries an ID. | Encode `path` injection (a behaviour change outside this fix). |

## Protection Added

| Acceptance criterion | Test | Before the fix | After |
|---|---|---|---|
| Params appended, for every method | `Execute_ParamsProvided_AppendsQueryStringToPath` (GET, POST, PUT, PATCH, DELETE), `Execute_MultipleParams_SendsEveryParam`, `Execute_EmptyPathWithParams_AppendsQueryToBaseUrl` | red: `Expected sent.Uri.PathAndQuery to be "/api/test?page=2" with a length of 16, but "/api/test" has a length of 9` | green |
| Reserved characters encoded and round-trip (`@`, space, `&`, `=`, `+`, non-ASCII, `%`, `#`, `?`) | `Execute_ParamValueWithReservedCharacter_PercentEncodesValue` (10 cases, including CR/LF as `%0D%0A`), `Execute_ParamValueWithQuerySyntax_RoundTripsAsSingleParameter`, `Execute_ParamKeyWithReservedCharacters_PercentEncodesKey` | red: `...could not find keys {"q"}` | green |
| Joined with `&` to a query already in `path` | `Execute_PathWithQuery_JoinsParamsWithAmpersand` | red | green |
| `params` wins over the same key in `path`, no duplicate | `Execute_ParamKeyAlsoInPathQuery_SendsOnlyParamsValue` (2 cases), `Execute_ParamKeyAlsoInPathQuery_KeepsOtherPathQueryPairs`, `Execute_PathQueryKeyPercentEncoded_ParamsValueStillWins`, `Execute_ParamKeyDiffersByCaseFromPathQueryKey_SendsBothKeys` | red: `"…st?status=old"` vs `"…st?status=new"` | green |
| A key-only pair in the path query (`?flag`) | `Execute_PathQueryKeyWithoutValue_KeptWhenParamsAddsAnotherKey`, `Execute_PathQueryKeyWithoutValue_ReplacedWhenParamsHasSameKey` | red against the unfixed library; with the `separator < 0` branch of `DecodedKey` removed: `ArgumentOutOfRangeException : length ('-1') must be a non-negative value` | green |
| Null or empty value | `Execute_ParamValueNullOrEmpty_SendsKeyWithEmptyValue` (2 cases) | red | green |
| Null or empty params change nothing | `Execute_NullParams_LeavesPathUntouched`, `Execute_EmptyParams_LeavesPathUntouched` (2 cases each) | green (preservation baseline) | green |
| The request body is untouched by params | `Execute_PostWithParams_KeepsRequestBody` | green (preservation baseline) | green |
| Params reach a real controller, in-process and out of process | component `SearchUser_ByQuery`, `SearchUser_MinAgeExcludes`, `SearchUser_ParamsOverridePathQuery`, `SearchUser_ByInjectedEmail` (after `GetUserById_ForQueryParams`); the same four in the integration suite | library fix reverted — component: 4 failed, 22 passed; integration: 4 failed, 31 passed. Messages: `Expected response.StatusCode to be HttpStatusCode.OK {value: 200}, but found HttpStatusCode.NotFound {value: 404}`, and a 404 body that reads `"User doesn't exist with email : "` instead of echoing the email and minimum age | component 26/26, integration 35/35 |
| Mock-side `params` matching unchanged | the existing mock interactions with `params:` in `01-user-lifecycle.yaml`, `02-user-errors.yaml`, `04-depends.yaml`, `05-graphql.yaml`; no mock code touched | green | green |
| Public API of `TestHttpClient` unchanged | the existing `HttpClientTests` call sites compile unchanged; the diff adds private members only | — | — |

## Open Questions

- Pre-existing and unchanged: `{{var}}` injected into `path` is not encoded, so an extracted value containing `/`, `?` or `#` changes the request path. Test-author-controlled data; now documented in `doc/test-file-format.md` and `doc/variable-extraction-and-injection.md`; recorded as a possible follow-up, not part of this fix.

## Constraints

- Public API of `TestHttpClient` unchanged; private helpers only; no model change.
- Mock-side `params` matching unchanged.
- No existing test expectation edited; no suite default changed.
- New example files are block-style YAML, tagged, registered in the csproj, and own their data.
- Behaviour change is announced in `CHANGELOG.md` (`[Unreleased]`, **Behaviour change**).

## Key Files

| Path | Role |
|---|---|
| `src/ConfIT/Runner/Http/TestHttpClient.cs` | The fix: private `BuildRequestUri` and helpers, used by `Execute` |
| `test/ConfIT.UnitTest/Server/Http/HttpClientTests.cs` | `QueryParamTests` (34 cases), `ExecuteAndCapture` and `DecodedQuery` helpers |
| `example/User.Api/Controller/UserController.cs` | `GET /api/user/search` action |
| `example/User.Api/Operation/Query/UserSearchQuery.cs` | Search query model |
| `example/User.Api/Operation/Query/UserSearchQueryHandler.cs` | Search handler: email match, optional minimum age, existing 404 envelope |
| `example/User.ComponentTests/TestCase/06-query-params.yaml` | Component proof, with mocks for the three dependency calls |
| `example/User.IntegrationTests/TestCase/09-query-params.yaml` | Integration proof against the real dependency |
| `example/User.ComponentTests/User.ComponentTests.csproj` | Registers the new component file |
| `example/User.IntegrationTests/User.IntegrationTests.csproj` | Registers the new integration file |
| `doc/test-file-format.md` | `params` row and the "`params` and the query string" section |
| `doc/variable-extraction-and-injection.md` | Injected `api.request.params` values are URL-encoded; `path` injection is not |
| `doc/test-execution-flow.md` | Request-building step |
| `skills/confit-component-tests/references/writing-tests.md` | `params` row and example index |
| `skills/confit-integration-tests/references/writing-tests.md` | `params` row and example index |
| `CLAUDE.md` | `TestHttpClient` description and DSL field note |
| `CHANGELOG.md` | `[Unreleased]` / Fixed, with the behaviour change |

## Verification

`bash .lattice/scripts/run-verification.sh .lattice/verification.yaml` — all six stages passed. Per-suite test counts only grew:

| Suite | Before | After |
|---|---|---|
| unit (net10.0 and net9.0, each) | 272 | 306 |
| component | 20 | 26 |
| component.applauncher | 7 | 7 |
| integration | 29 | 35 |
| skills (`check-testcases.py`, `verify-suite.sh`) | 0 errors | 0 errors on all three suites |

No existing test expectation was edited, skipped or weakened. Learning candidates are reported to the orchestrator; `operational-learnings.md` is not written during this run.
