# Reading Failure Output

When a test fails, ConfIT gives you field-level output rather than a raw JSON dump. Each failing field gets its own block showing exactly what was expected and what arrived. This doc explains how to read that output and what common patterns mean.

---

## Field-Level Body Failure

For each field that differs between expected and actual, ConfIT prints a block:

```
user.name
  expected: "alice"
  actual:   "bob"
```

There are three change types:

**Modification** — the field exists in both bodies but the values differ. Both expected and actual are shown:

```
status
  expected: "active"
  actual:   "pending"
```

**Missing field** — the field is in your expected body but absent from the actual response. The actual line shows `<missing>`:

```
email
  expected: "alice@example.com"
  actual:   <missing>
```

This usually means the API is not returning a field your test expects. Check the API response schema or look at the full "Actual:" body printed above the failure.

**Unexpected field** — the field is in the actual response but absent from your expected body. The expected line shows `<absent>`:

```
internalId
  expected: <absent>
  actual:   "srv-9182"
```

This usually means the API is returning extra fields your test didn't account for. Either add the field to `matcher.ignore` to suppress the check, set `matcher.mode: subset` to ignore every field the test does not mention, or add it explicitly to your expected body. See [matchers-and-patterns.md](matchers-and-patterns.md) for matcher configuration.

The header line `Response body mismatch:` appears once above all the field blocks for a given test.

---

## Nested Field Paths

Paths use dot notation for object nesting and bracket notation for arrays.

**Object nesting** — each level separated by a dot:

```
user.address.city
  expected: "London"
  actual:   "Paris"
```

**Array elements** — the array name followed by the zero-based index in brackets:

```
items[1].id
  expected: "abc-123"
  actual:   "xyz-456"
```

**Mixed** — arrays and objects can be combined arbitrarily:

```
orders[0].lines[2].sku
  expected: "WIDGET-99"
  actual:   <missing>
```

---

## Status Code Failure

The status code is checked first and reported on one line:

```
Status code: expected 404 (NotFound), but the response was 200 (OK)
```

A status mismatch does not hide the rest: the body checks still run, and anything wrong with the body is reported with it (see [Several failures in one run](#several-failures-in-one-run)). This holds whatever the body is: a `500` that answers with an empty body, an HTML error page, or a `charset` .NET cannot decode (read as UTF-8) still reports the status mismatch first.

---

## The request that failed

When a test fails after its request was sent — an assertion, a timeout, a refused connection, or an error while reading the response — ConfIT prints the request under the failure so you can repeat it without opening the test file:

```
Request that failed:
  POST http://localhost:5170/api/user?source=import
  Authorization: ***
  Content-Type: application/json; charset=utf-8
  Body:
    { "name": "alice", "email": "alice@example.com" }

Response:
  400 Bad Request in 41 ms
  Content-Type: application/json; charset=utf-8

curl:
  curl -X 'POST' 'http://localhost:5170/api/user?source=import' -H 'Authorization: ***' -H 'Content-Type: application/json; charset=utf-8' --data-raw '{ "name": "alice", "email": "alice@example.com" }'
```

- **A JSON body is printed as sent, indented over several lines**, and so is the text after `--data-raw`; the samples on this page are shortened to one line.
- **It is the request as sent**: variables injected, `params` encoded into the URL, the base address resolved to an absolute URL, and the headers that actually went out (including content headers and the client's defaults).
- **After a transport failure there is no response**: the block says `none — the request failed after N ms`, and the exception that reaches the test runner is the original one (`HttpRequestException`, `TaskCanceledException`, ...).
- **A failure before any request is sent** (an undefined `{{variable}}`, an unknown matcher) prints no block, and neither do passing or skipped tests.
- **Secrets are masked** in the request headers, the response headers and the `curl` line: `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, the header your `auth` block sets (so an `X-Api-Key` is covered without being listed) and every name in [`redactHeaders`](./suite-setup.md#redactheaders). A masked value is replaced completely by `***`. A failed header check hides these values too: a mismatch on a secret header says `the value is not the expected one (secret, not shown)`, and the `pattern`, `semantic` and `matcher.assert` (`$.headers[...]`) failures leave out the value and, for `assert`, the operand. Edit the `curl` line to add the real credential before you run it.
- **Bodies and URLs are printed as sent**, unmasked. Keep secrets in headers, not in a request body or query string, or they appear in the CI log of a failing test. This includes a value that came from an environment variable (`password: ${ADMIN_PASSWORD}`), a `{{variable}}` or a generator: the report shows what was sent, after injection, and ConfIT cannot tell a secret from any other value. Masking works by header name only (`redactHeaders`).
- **Where to read it**: it is test console output. `dotnet test` with the `minimal` console logger (the `make` default) hides a test's console output, so run the failing suite with `--logger "console;verbosity=detailed"` (for example `make component TEST_OPTS='--logger "console;verbosity=detailed"'`) or read the test run's stdout in CI.
- The `curl` line wraps each argument in single quotes, so a body containing a quote stays one shell argument.

---

## Text and XML responses

- A body that **contradicts its content type** reads `response body is not JSON (content type: application/json)` (or `is not valid XML (content type: application/xml)`) with `expected:` and `actual:` lines showing the start of the body.
- A JSON object expected against a **text** response reads `response body is not JSON (content type: text/plain) — a JSON body was expected, but the response was text`.
- XML that declares a DOCTYPE reads `response body is not valid XML` with the hint `the body declares a DOCTYPE, which is not allowed` (a DOCTYPE is refused before the XML is read).
- `bodyText` reads `Response bodyText mismatch:` with the expected and actual text JSON-escaped, so whitespace and line endings are visible.

---

## Several failures in one run

A response can be wrong in more than one way. ConfIT checks everything and reports it together in a single failure, instead of stopping at the first problem. One failure is the message on its own. Several get a count and numbered entries, in this order: the status code, each header, each [assertion](./matchers-and-patterns.md#assertions-assert), `bodyText`, each `semantic` matcher, each `pattern`, the array failures, then the body diff; the [mock checks](#mock-checks-verify-and-strict) come last.

```
4 verification failures:

1. Status code: expected 200 (OK), but the response was 500 (InternalServerError)

2. field 'id' [isUuid]: expected UUID format (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx) but got 'not-a-uuid'

3. field 'ref' [pattern ^A-\d+$]: value 'oops' does not match

4. Response body mismatch:

name
  expected: "alice"
  actual:   "bob"
```

- **`semantic` failures** read `field '<path>' [<matcher>]: <reason>`. A matcher on a field the response does not have reads `Semantic matcher '<matcher>': field '<path>' was absent from the response`.
- **Assertion failures** read `Assert <path> <operator> <operand>: <reason>` — `Assert $.body.items count 3: expected 3, actual 2`, or `Assert $.body.age gt 5: the value is a string, not a number (actual "abc")`; under `each` they add `(at $.body.items[1].age)`. They come after the headers and before the body.
- **Header failures** read `Header '<name>': expected '<value>', but the response had '<value>'`, or `... did not carry this header`, or `expected it to be absent, but the response had '<value>'`; a `Content-Type` without parameters reads `expected media type '<type>', but the response had '<type>'`; a rule failure reads `Header '<name>' [pattern <regex>]: value '<value>' does not match` or `Header '<name>' [<matcher>]: <reason>`. They come after the status code and before the body.
- **`pattern` failures** read `field '<path>' [pattern <regex>]: value '<value>' does not match`, with the full path of the field (`address.city`, `errors[1].path`). A pattern that matches no field at all is not a failure, so `errors__*__path` over an empty `errors` array passes.
- **Each wrong field is reported once.** A field handled by a `semantic` or `pattern` matcher is left out of the body diff whether it passed or failed.
- **Array failures** (with `arrayOrder: any`, or when an element only moved) read `Array '<path>': expected element <element> has no exact counterpart; its closest match in the response is <element>` (followed by the field-level difference), `Array '<path>': expected element has no counterpart in the response: <element>`, `Array '<path>': the response has an element that was not expected: <element>`, or `Array '<path>': an element moved: response position 0, expected position 2`.
- **Long text.** Two differing strings are shown in full as `expected` and `actual`, however long they are.

The failure is a `ConfITAssertionException` (namespace `ConfIT`); its `Failures` property holds each entry. It derives from `Exception` and references no test framework, so your test runner reports it as an ordinary failed test.

---

## Empty and Non-JSON Bodies

When a body is missing where one is expected, present where none is expected, or not JSON at all, ConfIT reports that instead of a field diff. The failure sits under the same `Response body mismatch:` header, with `expected:` and `actual:` lines and a hint. `<empty body>` stands for "no content".

**The test expects an empty body, but the response has one.** `response.body` is omitted or `null`, which asserts an empty response:

```
Response body mismatch:

expected an empty body, but the response has a body
  expected: <empty body>
  actual:   {"id":7,"name":"alice"}
  response.body is omitted or null; set it to assert this body (use `body: {}` when matchers claim every field)
```

Either set `response.body` to assert what the service sends, or fix the service if it should not send a body.

**The test expects a body, but the response is empty.** A `204`, or any response with no content (or only whitespace), has nothing to compare:

```
Response body mismatch:

response body was empty, but the test expects a body
  expected: {"name":"alice"}
  actual:   <empty body>
  to expect an empty response, omit response.body
```

**The response is text, not JSON.** A proxy's HTML error page or a plain-text message cannot be compared with a JSON `body`. A `text/*` response is text unless its body is a JSON object or array:

```
Response body mismatch:

response body is not JSON (content type: text/html; charset=utf-8) — a JSON body was expected, but the response was text
  expected: {"id":7}
  actual:   <html><body>Bad Gateway</body></html>
  assert text with `bodyText`, or with `matcher.assert` on $.bodyText
```

**The body contradicts its content type.** HTML behind an `application/json` label (or malformed XML behind an XML one) is reported without the "text" wording, and no `body` can match it:

```
Response body mismatch:

response body is not JSON (content type: application/json; charset=utf-8)
  expected: {"id":7}
  actual:   <html><body>Bad Gateway</body></html>
  the Content-Type says JSON, but the body is not valid JSON
```

`actual` shows the start of the text — about 200 characters, collapsed onto one line — and the full body is in the `Actual:` line printed above the failure. A text response does match a `body` that is a string equal to it (`body: OK` against a `text/plain` response `OK`); a body that contradicts its JSON or XML content type never matches `response.body`. If the status code is wrong as well, the status mismatch is reported first and this failure follows it in the same list (see [Several failures in one run](#several-failures-in-one-run)).

📄 Live example: [`User.IntegrationTests/TestCase/10-delete-user.yaml` — `DeleteUser`](../example/User.IntegrationTests/TestCase/10-delete-user.yaml)

📄 Pinned by: [`ConfIT.UnitTest/Pipeline/NonJsonBodyPipelineTests.cs`](../test/ConfIT.UnitTest/Pipeline/NonJsonBodyPipelineTests.cs) (the summary lines and the text-equals-string case); the hints are in `src/ConfIT/Matching/BodyPresence.cs`

---

## When the attempts run out

A test with [`api.retry`](./test-file-format.md#retry-delays-and-timeouts) that never passes fails with the **last** attempt's failures, led by the number of attempts:

```
Failed after 3 attempts. The last attempt:

Status code: expected 200 (OK), but the response was 500 (InternalServerError)
```

- **A failed verification** is still a `ConfITAssertionException`; the last attempt's own exception is its `InnerException`.
- **A transport error or timeout** keeps its own exception type (`HttpRequestException`, `TimeoutException`). The attempt count is printed above the request block: `Failed after 3 attempts; the last attempt's error follows`.
- **The request block describes the last attempt only**; earlier attempts leave no trace in the output.
- **A mistake in the definition is not retried.** An undefined variable, an unknown matcher, a `pattern` that is not a valid regular expression or an invalid setting fails once, before the first request (see [Mistakes in the definition](#mistakes-in-the-definition)).

📄 Pinned by: [`ConfIT.UnitTest/Pipeline/RetryPipelineTests.cs`](../test/ConfIT.UnitTest/Pipeline/RetryPipelineTests.cs)

---

## A request that timed out

`api.request.timeoutMs` gives up on one attempt after that long:

```
The request did not complete within 500 ms (api.request.timeoutMs)
```

The exception is a `TimeoutException`. With `retry`, a timed-out attempt counts as an attempt and is tried again while attempts remain. Without `timeoutMs`, the HTTP client's own timeout applies and surfaces as the `TaskCanceledException` it raises.

📄 Pinned by: [`ConfIT.UnitTest/Runner/Http/TestHttpClientTimeoutTests.cs`](../test/ConfIT.UnitTest/Runner/Http/TestHttpClientTimeoutTests.cs)

---

## Mock checks: `verify` and `strict`

A wrong call count names the stub (method, path and query) and both numbers:

```
Mock call count for GET /api/demo: expected 2 calls, got 1
```

The sentence changes with what the test asked for: `expected no calls, got 1`, `expected 1 to 3 calls, got 4`, `expected at least 2 calls, got 1`, `expected at most 1 call, got 2`, and, for a `verify` narrowed by a body, `expected 2 calls matching body {"email":"a@b.c"}, got 1`.

A call that matched no stub, in a `mock.strict: true` test, names the request and the closest stub:

```
Unmatched outbound request: GET /api/other?x=1 — closest stub: GET /api/demo
Unmatched outbound request (3 calls): GET /api/other — no stubs are registered
```

The tail is `closest stub: <the stub>`, `no stubs are registered`, or `no stub came close`.

- **They join the other failures.** Mock failures come after the status, header and body failures in the same list (`2 verification failures:` followed by a numbered list), so one run reports everything wrong.
- **They are checked once, after the last attempt**, so a retried test counts every attempt's calls.
- **A call the server logs late.** The mock server records a call just after it answers, so a failing check is read again for a moment before it is reported; a stub the service stopped waiting for (a delayed response it gave up on) can't be verified.

📄 Pinned by: [`ConfIT.UnitTest/Runner/Mock/MockVerificationTests.cs`](../test/ConfIT.UnitTest/Runner/Mock/MockVerificationTests.cs) and [`ConfIT.UnitTest/Pipeline/MockVerificationPipelineTests.cs`](../test/ConfIT.UnitTest/Pipeline/MockVerificationPipelineTests.cs)

---

## Setup and teardown steps

Hook and cleanup steps are tests too, so their failures read like test failures; what differs is what they stop.

- **A suite setup step fails** (`hooks.setup`): the suite does not start. The fixture's constructor throws, naming the key, the file and the step, and whatever the bootstrap had already started (the in-process host, the launched application) is stopped:

  ```
  hooks.setup step 'CreateSuiteUser' in 'Hooks/setup.yaml' failed: <the step's own failure message>
  ```

- **A suite teardown step fails** (`hooks.teardown`): nothing is thrown. The failure is printed, the step is a failed row in the summary, and the remaining steps still run:

  ```
  hooks.teardown step 'DeleteSuiteUser' failed: <the step's own failure message>
  ```

  If the hook runner itself cannot run, the line reads `hooks.teardown could not run: <message>`, and the infrastructure is still stopped.
- **A file's `teardown:` step** is its own row. It is **skipped, not failed**, when a variable it uses was never defined (the test that creates the data never extracted it) or when its own `depends:` did not pass, and it is skipped with the reason `no test of this file ran` when every test of its file was skipped.
- **A hook or teardown definition that cannot load** fails before anything starts:

  ```
  'hooks.setup' names 'Hooks/setup.yaml', which does not exist (looked in /work/Hooks/setup.yaml)
  'hooks.setup' file 'Hooks/setup.yaml': step 'CreateSuiteUser' needs an 'api' block, like a test
  Teardown step 'DeleteUser' in 'users.yaml' needs an 'api' block, like a test.
  'teardown' is a reserved key in 'users.yaml': it holds the file's teardown steps (step name -> step). A test cannot be named 'teardown'; rename it.
  ```

📄 Pinned by: [`ConfIT.UnitTest/SuiteHooksTests.cs`](../test/ConfIT.UnitTest/SuiteHooksTests.cs), [`ConfIT.UnitTest/Pipeline/BootstrappedSuiteLifecycleTests.cs`](../test/ConfIT.UnitTest/Pipeline/BootstrappedSuiteLifecycleTests.cs) and [`ConfIT.UnitTest/Pipeline/TeardownPipelineTests.cs`](../test/ConfIT.UnitTest/Pipeline/TeardownPipelineTests.cs)

---

## Mistakes in the definition

These fail the test, or the stub registration, **before the first request**, naming the key, and are never retried. The text is raised as an `InvalidDataException`.

| Message | Cause |
|---|---|
| `api.retry.attempts is required when api.retry is set` | `retry` without `attempts` |
| `api.retry.attempts must be at least 1, got 0` | `attempts` below 1 |
| `api.retry.intervalMs must be 0 or more, got -1` | a negative value (same wording for `api.delayBeforeMs` and `api.delayAfterMs`) |
| `api.request.timeoutMs must be at least 1, got 0` | a zero or negative timeout |
| `api.request.timeoutMs 200000 is larger than the HttpClient's own timeout of 100000 ms; raise HttpClient.Timeout or lower the value` | a per-attempt limit the client would never reach |
| `<test>: api.response.delayMs applies to mock responses only; remove it from the test's own expectation` | `delayMs`, `fault` or `contentType` on `api.response` |

A `pattern` that is not a regular expression fails the same way, before the first request and never retried, but is raised as an `ArgumentException` that names the key, the field and the pattern: `matcher.pattern 'status': '[' is not a valid regular expression (...)`, or `matcher.headers.pattern 'Location': ...` for a header.

A stub's definition names the interaction and the stub it matches:

| Message (after `mock.interactions[0] (GET /api/demo): `) | Cause |
|---|---|
| `has both 'response' and 'responses'; use one of them` | both keys on one stub |
| `'responses' is empty; list at least one response` | an empty list |
| `'verify' needs a 'response' or 'responses' to count calls to` | `verify` on a stub with no response |
| `verify needs 'count', or 'min' and/or 'max'` | an empty `verify` |
| `verify 'count' cannot be combined with 'min' or 'max'` | both kinds of count |
| `delayMs must be 0 or more, got -1` | a negative delay |
| `fault 'connectionReset' is not supported; use emptyResponse or malformedChunk (a connection reset is not offered)` | an unknown fault |
| `has both 'body' and 'bodyText'; a stub returns one body` | two bodies |
| `'fault' cannot be combined with 'body' or 'bodyText'; a faulted call has no body` | a body on a faulted call |
| `has both 'contentType' and a Content-Type header; use one` | two spellings of one header |

📄 Pinned by: [`ConfIT.UnitTest/Runner/ExecutionPlanTests.cs`](../test/ConfIT.UnitTest/Runner/ExecutionPlanTests.cs), [`ConfIT.UnitTest/Runner/Mock/MockStubResponseTests.cs`](../test/ConfIT.UnitTest/Runner/Mock/MockStubResponseTests.cs) and [`ConfIT.UnitTest/Pipeline/MockFieldsPipelineTests.cs`](../test/ConfIT.UnitTest/Pipeline/MockFieldsPipelineTests.cs)

---

## What the Matcher Pipeline Means for Failures

Before the diff runs, ConfIT applies any matchers you have configured. `semantic`, `ignore` and `assert` remove their fields from both sides; `pattern` removes its fields from the response only, so leave them out of the expected body. This means:

- A field that **passes** its semantic or pattern check is removed before the diff and will not appear in the failure output — even if the values were technically different. That is the intended behaviour.
- A field that **fails** its semantic or pattern check is reported on its own line, above the `Response body mismatch:` block, and is also left out of that block, so it appears once.
- A field listed in `ignore` is stripped unconditionally from both sides and never appears in the diff.

If you expected a field to appear in the diff but it does not, check whether it is covered by a matcher. See [matchers-and-patterns.md](matchers-and-patterns.md).

---

## Suite Summary Table

At the end of a suite run, `TestResultCollector` prints a grouped summary:

```
══════════════════════════════════════════════════════
  Suite Summary
══════════════════════════════════════════════════════

  errors.json
    ✓  ShouldReturnErrorIfUserNotExist               43ms
    ✗  ShouldNotCreateAUser_WhenValidationFails       89ms

  user.json
    ✓  ShouldCreateAUser                            112ms
    ✓  ShouldGetUserById                             38ms

──────────────────────────────────────────────────────
  Total: 4   ✓ 3 passed   ✗ 1 failed   ⏭ 0 skipped
──────────────────────────────────────────────────────
```

The table prints once when the suite finishes, grouped by the source file each test came from. `dotnet test` shows it only from `--logger "console;verbosity=normal"` up; with the default `minimal` logger it is not printed. Failed test names are highlighted. This lets you see at a glance which file has failures without scrolling through all the per-test output.

See [suite-setup.md](suite-setup.md) for how to wire up `TestResultCollector` in your fixture.

---

## Debugging Tips

**Read the full bodies first.** Before the failure message, ConfIT prints the complete actual and expected bodies:

```
Actual:   {"id": 42, "name": "bob", "status": "pending"}

Expected: {"name": "alice", "status": "active"}
```

These are printed before any matcher processing, so they reflect what the API actually returned and what your test definition says. Check here first before digging into individual field failures.

**Enable mock server logs for component tests.** If a component test fails and the error looks like an unexpected response rather than a field mismatch, the mock may not have matched the incoming request. Set `enableLogs: true` under `component.mock` in `suite.config.yaml` (the `EnableMockServerLogs` property of `SuiteConfig`, when you wire it by hand) to see WireMock's incoming request log. The log shows exactly what request arrived and why the mock responded the way it did. With `strict: true` on the test's `mock:` block an unmatched call also fails the test and names the closest stub.

**`<missing>` usually means the API is not returning a field.** Verify the API response schema. Check the "Actual:" body above the failure to confirm the field is absent.

**`<absent>` usually means the API is returning extra fields.** Add them to `matcher.ignore` to suppress the check, or add them to your expected body to assert their values explicitly.

**Skipped tests appear in the summary but not in the failure output.** If a test count looks off, check the `⏭` skipped count in the summary footer. See [test-filtering.md](test-filtering.md) for how filters interact with which tests run.
