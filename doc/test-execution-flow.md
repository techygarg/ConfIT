# Test Execution Flow

This document shows what happens from the moment a test suite starts to the moment it finishes. All three suite types — component (in-process), component (command), and integration — share the same test execution loop. They differ only in how the service under test is started.

---

## Component Test — In-Process Mode

The service boots inside the test process. No network ports, no external processes.

```
┌─────────────────────────────────────────────────────────────┐
│  xUnit starts fixture                                        │
│                                                             │
│  1. SuiteBootstrapper.ForComponent<Startup>(configFile, …)  │
│     • Loads + validates suite.config.yaml                   │
│     • WebApplicationFactory boots service in-process        │
│     • Service uses InMemory DB / test config                 │
│     • onStarted callback → seed test data (if provided)     │
│                                                             │
│  2. WireMock: one server per test, on MockServerUrl         │
│     (started with the test class instance, not here)        │
└───────────────────────┬─────────────────────────────────────┘
                        │
              ┌─────────▼──────────────────────────────────┐
              │  For each test case in TestCase/ folder:    │
              │                                             │
              │  Load test file (JSON or YAML)              │
              │    └── TestReader discovers .json/.yaml/.yml│
              │                                             │
              │  Filter check                               │
              │    └── Skip if tag / name filter active     │
              │                                             │
              │  Mock setup                                 │
              │    └── HttpMockServer registers WireMock    │
              │        stubs from mock.interactions         │
              │                                             │
              │  HTTP request sent                          │
              │    └── TestHttpClient → in-process server  │
              │                                             │
              │  Response validated                         │
              │    ├── Status code and headers checked      │
              │    ├── assert expressions evaluated         │
              │    ├── Body matchers (semantic/pattern/     │
              │    │   ignore) applied                      │
              │    └── Field-level diff reported on fail    │
              │                                             │
              │  Result recorded                            │
              │    └── TestResultCollector.Record(pass/fail)│
              └─────────────────────────────────────────────┘
                        │
              ┌─────────▼─────────────────┐
              │  xUnit disposes fixture    │
              │  TestResultCollector       │
              │    prints suite summary    │
              └────────────────────────────┘
```

---

## Component Test — Command Mode (AppLauncher)

The service runs as a real external process started by the test fixture. Works with any language or framework.

```
┌─────────────────────────────────────────────────────────────┐
│  xUnit starts fixture                                        │
│                                                             │
│  1. SuiteBootstrapper.ForCommand(configFile)                │
│     • Loads + validates suite.config.yaml                   │
│     • Runs shell command (e.g. dotnet run --no-build ...)   │
│     • Injects env vars (ASPNETCORE_ENVIRONMENT, etc.)       │
│     • Polls readiness probe (HTTP 2xx or TCP port)          │
│       ┌── process exits early → throw with stderr tail      │
│       └── timeout elapsed → kill process, throw             │
│     • App starts, self-seeds data, configures from env      │
│     • Builds TestHttpClient.Create(cfg.Api.Url, authProvider)│
└───────────────────────┬─────────────────────────────────────┘
                        │
              ┌─────────▼──────────────────────────────────┐
              │  Same execution loop as in-process mode    │
              │  (load, filter, mock setup, send, validate, │
              │   record result)                            │
              └─────────────────────────────────────────────┘
                        │
              ┌─────────▼─────────────────┐
              │  xUnit disposes fixture    │
              │  hooks.teardown runs       │
              │    (if set)                │
              │  TestResultCollector       │
              │    prints suite summary    │
              │  AppLauncher.Dispose()     │
              │    stopCommand or kill,    │
              │    then waits for the port │
              └────────────────────────────┘
```

---

## Integration Test

Services run out-of-process (started by the CI pipeline or `make integration`). ConfIT connects to their URLs. `TEST_ENVIRONMENT` selects which environment config to use.

```
┌─────────────────────────────────────────────────────────────┐
│  Services already running (started externally)              │
│                                                             │
│  xUnit starts fixture                                        │
│                                                             │
│  1. SuiteBootstrapper.ForIntegration(configFile, env?)      │
│     • Read TEST_ENVIRONMENT env var (or use default)        │
│     • Load named environment block (local / qa / staging)   │
│     • Resolve ${ENV_VAR} for URLs, tokens                   │
│     • Return IntegrationConfig                               │
│     • Builds TestHttpClient.Create(cfg.Api.Url, authProvider)│
│     • Auth token injected per request if auth block set     │
└───────────────────────┬─────────────────────────────────────┘
                        │
              ┌─────────▼──────────────────────────────────┐
              │  Same execution loop                        │
              │  (no WireMock — real dependencies run)      │
              └─────────────────────────────────────────────┘
                        │
              ┌─────────▼─────────────────┐
              │  xUnit disposes fixture    │
              │  TestResultCollector       │
              │    prints suite summary    │
              └────────────────────────────┘
```

---

## The Common Execution Loop

Every suite type runs the same loop regardless of startup mode. One iteration per test case. A file's `teardown:` steps are further iterations after its tests ([`teardown`](./test-file-format.md#teardown)); the suite hooks run the same loop before the first test and when the suite is disposed ([suite hooks](./suite-setup.md#suite-hooks)).

```
test case (name + body)
        │
        ▼
   Dependency check ── prereq failed/skipped ──→ ⏭ Skip (reason recorded in summary)
   TestDependencyStore.CheckPrerequisites()
   skips if any entry in depends: failed or was skipped
   (an entry with no result at all fails the test instead)
        │
        ▼
   Filter check ──── filtered out ──→ ⏭ Skip (logged, not failed)
   (a teardown step of the file skips this check, and is skipped instead when no test of its
    file ran; one that uses a variable nobody extracted is skipped, never failed)
        │
        ▼
  Variables injected and the definition checked   (once, before anything is sent)
  • {{injected}} variables, {{$generated}} values, test `vars` and ${ENV} values substituted
  • matcher specs, `assert` entries and the pacing settings (api.retry, api.delayBeforeMs / delayAfterMs,
    api.request.timeoutMs) validated: a bad value fails the test here, naming the key;
    nothing is retried that the definition alone got wrong
        │
        ▼
  Mock setup
  HttpMockServer.Initialize() registers WireMock stubs
  from mock.interactions in the test definition
        │
        ▼
  ITestProcessor.Before()   (if registered — legacy, optional; the stubs are already registered)
        │
        ▼
  delayBeforeMs   (once; not before each retry)
        │
        ▼
  ┌─── attempt loop — one pass unless `api.retry` is set ─────────────────────────────┐
  │ HTTP request built
  • method, path, headers from test definition
  • params URL-encoded and appended to path as the query string
  • body from inline body or bodyFromFile
        │
        ▼
  HTTP request sent  ──→  service under test
        │
        ◄──────────────────  HTTP response
        │
        ▼
  Response body read
  • empty or whitespace-only → JSON null
  • kind from Content-Type: JSON → parsed, XML → converted to JSON, text → a string
    (no recognised type: JSON if it parses, else text); the raw text is kept for $.bodyText
  • a body that contradicts its JSON/XML label → its raw text, flagged so it can never match `body`
  • never throws — the status code is checked before the body
        │
        ▼
  ITestProcessor.After()    (if registered — legacy, optional)
        │
        ▼
  Response validation   (an attempt that is not the last and fails here — or in the send or the read —
  │                     waits `intervalMs` and starts over; the last attempt's failure is the test's)
  ├── status code: exact match — checked first, and it never stops the checks below
  ├── headers: each header listed in `response.headers` / `matcher.headers`
  ├── assert: each `matcher.assert` entry, then `bodyText` (the exact raw text), when the test states them
  ├── empty body: an omitted `body` expects an empty response;
  │   an empty or non-JSON response against a `body` fails
  ├── semantic matchers: isUuid, isIsoDate, greaterThan, …
  ├── pattern matchers: regex on named fields
  ├── ignore: fields stripped from both sides before diff
  └── body diff: JsonDiffPatch field-level comparison
      Every failure is collected and thrown together as one ConfITAssertionException
  └─────────────────────────────────────────────────────────────────────────────────────┘
        │
        ▼
  Mock checks   (once, after the last attempt — a retry can never satisfy a count)
  ├── `verify`: how many times the service called each stub that declares one
  └── `mock.strict`: any outbound request no stub matched, with the closest stub named
      Their failures follow the response failures in the same ConfITAssertionException
        │
        ├── pass ──→ extract, save the response, TestResultCollector.Record(Passed)
        │
        └── fail ──→ field-level error output printed
                     TestResultCollector.Record(Failed)
                     test marked failed in xUnit
        │
        ▼
  delayAfterMs   (once, after the result is recorded and the output printed — passed or failed)
```

Inside the loop, `ITestProcessor.After` and the comparison output run **once**, for the attempt that ended the loop; `Before`, mocks, `vars`, `extract` and the saved response also happen once. Each attempt is its own request, so the failure report shows the last one. See [`api.retry`](./test-file-format.md#retry-delays-and-timeouts).

---

## Suite Summary

After all tests run, the fixture's `Dispose()` is called. `TestResultCollector` prints a table grouped by source file:

```
══════════════════════════════════════════════════════
  Suite Summary
══════════════════════════════════════════════════════

  01-user-lifecycle.yaml
    ✗  CreateUser                                  580ms
    ⏭  GetUserById
         └─ prerequisite 'CreateUser' failed
    ⏭  GetUserByEmail
         └─ prerequisite 'CreateUser' failed

  02-user-errors.yaml
    ✓  GetUser_NotFoundByEmail                      43ms
    ✓  CreateUser_ValidationFailure                 89ms
    ✓  GetUser_NotFoundById                         31ms

──────────────────────────────────────────────────────
  Total: 6   ✓ 3 passed   ✗ 1 failed   ⏭ 2 skipped
──────────────────────────────────────────────────────
```

Skipped tests show a `└─` line naming the direct prerequisite that did not pass. See [Test Dependency Graph](./test-dependency-graph.md) for skip semantics and cascading behavior.

See [Reading Failure Output](./failure-output.md) for how to interpret per-field failure messages.
