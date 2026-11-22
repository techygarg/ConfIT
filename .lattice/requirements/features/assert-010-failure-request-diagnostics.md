---
feature: Failures That Show the Request
epic: Remove the Capability Ceiling
status: approved
priority: P1
depends_on: [FIX-001, FIX-003]
personas: [debugging-developer, ci-engineer]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [ASSERT-010] Failures That Show the Request

## Problem Statement

When a ConfIT test fails, the console shows the actual and expected response bodies and the failing fields, but not the request that produced them. To reproduce a failure, the reader must rebuild the request by hand from the YAML, the extracted variables, the base URL and the auth configuration. For a transport failure such as a timeout or a refused connection there is only the exception message. A CI engineer reading a red pipeline has no local environment to replay against. Printing requests naively would put bearer tokens and cookies into CI logs, so the request can be shown only if secrets are masked.

## User / Personas

**debugging-developer** — investigates a failing test, often one they did not write. Wants to see exactly what was sent and to replay it from a terminal without reconstructing it from the test file.

**ci-engineer** — reads the log of a failed pipeline run, with no local checkout to replay against. Needs the request in the log, and cannot accept credentials appearing in a log that many people can read.

## Scope

**In scope:**
- On any failure after a request has been attempted, print the method, the absolute URL including the query string, the request headers, the request body, the response status, the response headers, the elapsed time of the request and a ready-to-paste `curl` command
- The failure kinds covered are assertion failures, transport failures (timeout, refused connection) and any other exception raised after the request was attempted
- For a transport failure there is no response, so the status and response headers are omitted
- Masking of `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, the header the configured auth provider sets, and every header named in a configurable `redactHeaders` list, in every place they are printed including the `curl` command
- Passing and skipped tests print nothing extra
- The exception that reaches the test runner keeps its original type
- `doc/failure-output.md` describes the block, the masking rules and the body limitation

**Out of scope:**
- Machine-readable reports (JUnit, HTML) — TOOL-002.
- Printing the request and response of passing tests (a verbose mode) or exporting a HAR file.
- Masking secrets inside request or response bodies, or inside URL query strings. Bodies and URLs are printed as sent.
- The mock server's request log (`mock.enableLogs`) and checks on the outbound calls of the service under test (MOCK-001).
- Fixing which request headers `TestHttpClient` sends, such as content headers it does not forward (a recorded follow-up). The block prints what was actually sent.

## Boundary Conditions

- A failure raised before a request is attempted (an undefined `{{variable}}`, an unknown matcher, an invalid test definition) has no request to show and prints nothing extra.
- Header-name matching for masking is case-insensitive, and a masked value is replaced completely by `***`, with no partial reveal.
- The auth provider's header name is the one the configured provider reports for itself, so an API-key header such as `X-Api-Key` is masked without being listed.
- The printed request is the request as sent: variables injected, `api.request.params` encoded into the URL (FIX-001).
- Elapsed time is the time from sending the request to receiving the response or failing, in milliseconds.
- Response bodies are already printed today as `Actual:`, so printing them adds no new exposure. Request bodies are test data from the repository plus any injected `${ENV_VAR}` values, which are printed unmasked.

## Assumptions

- FIX-001 is in place, so the absolute URL includes the query string. FIX-003 is in place, so a failure carries one consolidated message.
- The console is the place CI engineers read test output, and the structured console channel is the one the existing `Actual:` and `Expected:` output uses.
- The default list of masked headers is a floor. Teams add their own names through `redactHeaders`.
- Secrets belong in headers (the suite's `auth` block); a team that puts a secret in a request body or query string accepts that it is printed on failure.

## Scenarios

### Scenario 1: Assertion failure shows the request that caused it

A test fails on a body mismatch, and the reader sees what was sent and what came back without opening the test file.

**Acceptance Criteria:**
- Given a test whose response body does not match the expectation, when it fails, then the test's console output contains the request method, the absolute URL, the request headers and the request body
- Given the same failure, when the console output is read, then it also contains the response status, the response headers and the elapsed time of the request
- Given the same failure, when the console output is read, then it contains a `curl` command with the same method, absolute URL, request headers and request body
- Given a test with `api.request.params: { email: a@b.c }`, when it fails, then the printed URL and the `curl` command include the encoded query string
- Given a request that used an injected `{{userId}}`, when the test fails, then the printed request shows the resolved value, not the placeholder
- Given a request body that contains a single quote, when the test fails, then the `curl` command keeps the body as one shell argument, with the quote escaped

### Scenario 2: Transport and other failures show the request too

A timeout, a refused connection or a later error is reported with the same block, and the original exception reaches the test runner.

**Acceptance Criteria:**
- Given the service refuses the connection, when the test fails, then the console output shows the method, the absolute URL, the request headers, the request body, the elapsed time and a `curl` command, and shows no response status or response headers
- Given a request that times out, when the test fails, then the same block is printed and the original timeout exception type reaches the test runner
- Given a failure raised after the response arrived that is neither an assertion nor a transport failure, such as an `extract` path that matches nothing, when the test fails, then the block is printed and the exception type is unchanged
- Given a failure raised before any request is attempted, such as an undefined `{{variable}}`, when the test fails, then no request block is printed

### Scenario 3: Secrets never appear in the output

Credentials are masked wherever the request or response headers are printed, including in the `curl` command.

**Acceptance Criteria:**
- Given a suite with bearer auth whose token is `t0ps3cret` and a failing test, when the console output is searched, then the `Authorization` header shows `***` and the string `t0ps3cret` appears nowhere in the output, including the `curl` command
- Given a failing test whose request carries `Proxy-Authorization` and `Cookie` and whose response carries `Set-Cookie`, when the console output is read, then each of those headers shows `***`
- Given an API-key auth provider that sends its token in `X-Api-Key`, when a test fails, then `X-Api-Key` shows `***` although it is not in the default list
- Given `redactHeaders` lists `X-Internal-Secret` and the request carries `x-internal-secret: abc`, when the test fails, then the printed header and the `curl` command show `***` in place of `abc`
- Given a transport failure on a request that carries an `Authorization` header, when the console output is searched, then the token appears nowhere

### Scenario 4: Passing tests print nothing extra

The request block is for failures only, so the output of green runs does not grow.

**Acceptance Criteria:**
- Given a passing test, when its console output is compared with the output before this feature, then the two are identical
- Given a test skipped by a filter or by `depends:`, when its console output is read, then it contains no request block
- Given the example component and integration suites pass, when their console output is read, then it contains no request block

## Implementation Notes

1. Request and response record with the failure block — method, URL, headers, body, status, elapsed time and `curl` for assertion failures.
2. Transport and other failures — the same block without a response, with the original exception type preserved.
3. Masking — the default list, the auth provider's header and `redactHeaders`, applied on every output path.
4. Quiet success path — nothing extra for passing and skipped tests.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`; existing subclasses compile and behave unchanged.
- `ResultMatcher.MatchResponseBody` and `MatchResult` keep their current public shape.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape. `TestHttpClient` keeps its public API: `Execute(TestApi)` still works, and capturing the exchange arrives as an additional overload, never as an optional parameter.
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency.
- `redactHeaders` is an optional setting. A suite that does not set it gets the default masked list, and a passing run behaves exactly as it does today.
- Output goes through the structured console channel that already carries `Actual:` and `Expected:`, not through `ITestOutputHelper`, which would duplicate it in the failure report.
- Masking is applied before anything is written: no output path (console, test logger, failure message, saved response file, `curl` command) may carry an unmasked secret. This feature is checked against secure-coding guidance for the trust boundary.
- Negative paths (the token never appears and `***` does, transport failures, other exception types preserved) are proven in the unit-test pipeline harness, not in the example suites, because the example suites must pass. The component and integration suites only confirm that passing output is unchanged, so no new example YAML cases apply to this feature.
- `tools/check-testcases.py` reports 0 errors on all three example suites, and `tools/verify-suite.sh` does not flag `redactHeaders`.
- Docs and skills are updated in the same change: `doc/failure-output.md`, `doc/suite-setup.md` (`redactHeaders`) and the skills' troubleshooting references.
- Defer rather than compromise if: not expected (the roadmap names no trigger for this feature).

## Open Questions

- [x] Where is `redactHeaders` configured? Decision: as a list of header names under the `component` section and under each integration environment block of `suite.config.yaml`. Reason: those sections already hold per-environment request settings such as `auth`, and the roadmap names the setting without a location.
- [ ] Should values injected from `${ENV_VAR}` into request bodies or query strings be masked as well? Non-blocking: the roadmap limits masking to headers, so this feature documents that bodies and URLs are printed as sent and advises keeping secrets in headers. Widening the policy is a follow-up decision for the maintainer.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 9 (ASSERT-010)
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 14 (machine-readable reports and failure diagnostics), diagnostics half
- Depends on (no spec files): FIX-001 Send `api.request.params`; FIX-003 Drop FluentAssertions 8; report every failure
- Builds on (shipped): [ASSERT-002 Field-Level Failure Output](assert-002-field-level-failure-output.md) — the console output this block extends
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
