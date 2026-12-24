# Test work that settles later

**You need this when** the state a test asserts on is not there yet when the call returns: a job that is queued and runs in the background, a replica that lags the write, a queue consumer that reacts a moment later. The first read says `pending`, the test fails, and a fixed sleep in C# would make it slow and still flaky.

## The idea

ConfIT does not wait for a condition; it **re-sends the request and re-verifies the response** until the test's own expectation holds, or the attempts run out. The expectation you already wrote (a body, a matcher, an assertion) *is* the poll condition. There is no separate "wait until" to learn.

## Step 1: write the test as if the work had finished

Start with the test you would write for a service that answers instantly: create the job, then read it back and expect `done`.

```yaml
CreateJob_ForPolling:
  tags: [retry, rerunnable]
  api:
    request:
      method: POST
      path: /api/jobs
    response:
      statusCode: 201
      body:
        status: pending
      extract:
        jobId: $.body.id
      matcher:
        semantic:
          id: isUuid

PollJob_UntilDone:
  tags: [retry, rerunnable]
  depends: [CreateJob_ForPolling]
  api:
    request:
      method: GET
      path: "/api/jobs/{{jobId}}"
    response:
      statusCode: 200
      body:
        id: "{{jobId}}"
        status: done
```

Run it. It fails: the first read says `pending`. That is the failure retry exists for.

## Step 2: add `retry`

```yaml
PollJob_UntilDone:
  depends: [CreateJob_ForPolling]
  api:
    retry:
      attempts: 5          # total sends, the first included; 1 means no retry
      intervalMs: 100      # the wait between a failure and the next send (default 0)
    request:
      method: GET
      path: "/api/jobs/{{jobId}}"
    response:
      statusCode: 200
      body:
        id: "{{jobId}}"
        status: done
        reads: 3           # the example service counts reads; 3 proves it really was sent 3 times
```

The example service answers `pending` twice and `done` on the third read, counted, not timed, so the test is deterministic. `reads: 3` passes only if the request was sent three times: assert something the feature decides, so a test that passes without the retry can't hide.

## Step 3: choose the numbers

The longest a retried test can take is about `attempts × (timeout + interval)`, plus any delays. ConfIT sets no overall cap; you do.

- **`intervalMs`**: how long you are willing to wait between looks. Short enough to be quick, long enough that the work can progress.
- **`attempts`**: set `attempts × intervalMs` a little above the longest settle time you accept. If the job normally finishes in 2 s, `attempts: 10` with `intervalMs: 500` gives it 5 s.
- Keep both small in a component test (tens or hundreds of milliseconds) and as large as the environment needs in an integration test.

## Step 4: bound each attempt with `timeoutMs`

A hung endpoint should not eat the whole budget. `api.request.timeoutMs` gives up on **one attempt** after that long; the attempt counts as failed and is retried while attempts remain.

```yaml
RetryAfterTimeout_SlowFirstRead:
  depends: [CreateJob_ForPolling]
  api:
    retry:
      attempts: 3
      intervalMs: 0
    request:
      method: GET
      path: "/api/jobs/{{jobId}}/slow-first"
      timeoutMs: 500         # the first read sleeps 1.5 s; the retry gets an answer at once
    response:
      statusCode: 200
      body:
        id: "{{jobId}}"
        reads: 2
```

`timeoutMs` may not exceed the HTTP client's own timeout (100 seconds unless you changed `HttpClient.Timeout`); a larger value is rejected before the request, naming both numbers.

## Step 5 (rarely): pause with `delayBeforeMs` and `delayAfterMs`

Polling is better than sleeping, but a fixed pause has its place: `delayBeforeMs` waits once before the first attempt, `delayAfterMs` waits once after the test (passed or failed) so work it started can settle before the next test. The `delayBeforeMs` wait is part of the test's reported duration; the `delayAfterMs` wait is not.

```yaml
GetJob_WithDelaysAndATimeoutThatIsNotHit:
  api:
    delayBeforeMs: 100
    delayAfterMs: 100
    request:
      method: GET
      path: "/api/jobs/{{pacingJobId}}"
      timeoutMs: 5000
```

📄 Live example: [`User.IntegrationTests/TestCase/17-retry-and-timeout.yaml`](../example/User.IntegrationTests/TestCase/17-retry-and-timeout.yaml) (the same tests run in-process as [`User.ComponentTests/TestCase/14-retry-and-timeout.yaml`](../example/User.ComponentTests/TestCase/14-retry-and-timeout.yaml))

## What is retried, and what happens once

| Retried on every attempt | Done once |
|---|---|
| the request, and its verification: status, headers, `assert`, `bodyText`, body | variable injection, `vars`, mock registration, `ITestProcessor.Before` |
| a transport error, and a timeout | `extract`, the saved response, the result row |
| | `ITestProcessor.After` and the comparison output (for the attempt that ended the loop) |
| | mock checks (`verify`, `mock.strict`), after the last attempt |

A mistake in the definition (an undefined variable, an unknown matcher or operator, a bad `retry` value) fails once, before the first request, and is never retried.

## What can go wrong

| Symptom | Cause | Fix |
|---|---|---|
| `Failed after 3 attempts` | the state never settled within the budget | check by hand that it settles at all, then raise `attempts` or `intervalMs` |
| the expectation can never hold | it asserts a value that changes on every attempt (a timestamp, a counter) | claim the field with a matcher (`isIsoDateTime`, `lessThan(n)`) or `ignore` it |
| a POST created several records | `retry` re-sends the request, side effects included | poll with a GET; if a POST must be retried, make it idempotent (send a generated key from `vars`, which is injected once, so every attempt carries the same one) |
| the test is slow although the work finishes quickly | `intervalMs` is large | lower it; the first attempt happens immediately |
| `api.request.timeoutMs … is larger than the HttpClient's own timeout` | a limit the client would never reach | lower it, or raise `HttpClient.Timeout` on the client you pass to `TestHttpClient` (manual wiring; the bootstrapper uses the default) |

## Where to read more

[Retry, delays and timeouts](./test-file-format.md#retry-delays-and-timeouts) is the reference, with every rule. [When the attempts run out](./failure-output.md#when-the-attempts-run-out) shows the failure. With mocks, a stub's `responses` advance across attempts and `verify` counts every attempt: see [Simulate a failing dependency](./simulating-dependency-failures.md).
