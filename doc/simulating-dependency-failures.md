# Simulate a failing dependency

**You need this when** you write component tests for a service that calls other services, and you want to know what it does when they misbehave. A real dependency fails on its own schedule; a stub fails on demand. The service's timeout, retry, error-mapping and fallback code is the code that otherwise goes untested.

This guide is for **component** suites (the service runs in-process, or as a real process, and its dependencies are WireMock stubs). Integration suites have no mocks by design.

## The idea

Give a stub one of five behaviours, check what the service did about it, and assert the **outcome** the service owes its caller, not the exact exception its HTTP client happened to raise.

| What the dependency does | Stub | The service should… | Example test |
|---|---|---|---|
| answers too slowly | `delayMs` longer than the service's timeout | time out and answer `504` | `CreateUser_DependencyTooSlow` |
| drops the connection | `fault: emptyResponse` | retry once, then answer `502` | `CreateUser_DependencyKeepsDroppingTheConnection` |
| fails once, then recovers | `responses: [fault, 200]` and `verify: count: 2` | retry and succeed | `CreateUser_DependencyDropsOnceThenRecovers` |
| fails with a 5xx, then answers (slowly) | `responses: [500, 200 with delayMs]` | retry and succeed | `CreateUser_DependencyFailsThenAnswersSlowlyInsideASequence` |
| answers in the wrong format | `contentType: text/plain`, `bodyText: OK` | map it to `502` | `CreateUser_DependencyAnswersWithPlainText` |

The service in the example project does exactly this; its mapping (a timeout is a `504`, a dropped connection or an unreadable answer is a `502`, and a `5xx` or a dropped connection is tried a second time) is the behaviour the tests pin.

## Step 1: write the healthy path first

A failure test is only meaningful against a working baseline. Stub every call the service makes, and assert the success:

```yaml
CreateUser_Healthy:
  vars:
    email: "{{$randomEmail}}"
  mock:
    interactions:
      - request:
          method: GET
          path: "/api/demo/{{email}}"
        response:
          statusCode: 200
          body: &valid_body
            isValid: true
        verify:
          count: 1
      - request:
          method: GET
          path: /api/demo
          params:
            email: "{{email}}"
        response:
          statusCode: 200
          body: *valid_body
        verify:
          count: 1
      - request:
          method: POST
          path: /api/demo
          body:
            email: "{{email}}"
        response:
          statusCode: 200
          body: *valid_body
        verify:
          count: 1
  api:
    request:
      method: POST
      path: /api/user
      body:
        name: healthy
        email: "{{email}}"
        age: 30
    response:
      statusCode: 201
      body: {}
      matcher:
        semantic:
          id: greaterThan(0)
```

`verify: count: 1` states how often the service must call the stub; with `mock.strict: true` on the test, any call you did not declare fails it ([Checking what the service called](./mock-interactions.md#checking-what-the-service-called--verify)).

## Step 2: make one stub misbehave

**Slow.** The delay must be longer than the timeout the service uses. In the example, the component-test settings give the dependency a 1 s timeout (`JustAnotherService:TimeoutMs`), and the stub waits 1.5 s:

```yaml
- request:
    method: GET
    path: "/api/demo/{{email}}"
  response:
    statusCode: 200
    delayMs: 1500
    body:
      isValid: true
```

```yaml
response:
  statusCode: 504
  body:
    error:
      status: 504
      code: GatewayTimeout
      description: The dependency did not answer in time
```

How the service gets that timeout is the service's business. In-process, it is the settings file named by `startup.settings`; for a service started as a real process, set it with `env:` in `suite.config.yaml` ([Step 3 of command mode](./app-launcher.md#step-3--add-suiteconfigyaml-to-your-test-project)).

**Dropped.** A fault breaks the connection instead of answering:

```yaml
- request:
    method: GET
    path: "/api/demo/{{email}}"
  response:
    fault: emptyResponse       # or malformedChunk: send the start of a response, then drop the line
  verify:
    count: 2                   # the first call and the service's one retry
```

A fault has no status or body, so `fault` cannot be combined with `body` or `bodyText`.

**Wrong format.** A stub is JSON unless you say otherwise:

```yaml
- request:
    method: GET
    path: "/api/demo/{{email}}"
  response:
    statusCode: 200
    contentType: text/plain
    bodyText: OK
```

## Step 3: let it recover, with a sequence

A dependency that fails and then works is a **list** of responses, served in call order, the last repeating:

```yaml
- request:
    method: GET
    path: "/api/demo/{{email}}"
  responses:
    - fault: malformedChunk      # the first call is cut short
    - statusCode: 200            # every call after it succeeds
      body:
        isValid: true
  verify:
    count: 2                     # proves the service tried again
```

A sequence advances for the whole test and starts again for the next one. Delays and faults work inside it, so "a 500, then a 200 that takes 300 ms" is a two-entry list. `verify` counts every call, each retry included.

📄 Live example: [`User.ComponentTests/TestCase/16-mock-faults.yaml`](../example/User.ComponentTests/TestCase/16-mock-faults.yaml) (also run against the service as a real process in [`User.ComponentTests.AppLauncher/TestCase/05-mock-faults.yaml`](../example/User.ComponentTests.AppLauncher/TestCase/05-mock-faults.yaml)), and [`15-mock-verification.yaml`](../example/User.ComponentTests/TestCase/15-mock-verification.yaml) for sequences and `verify`

## What the service's client sees

Both faults abort the connection from the server side, so the call fails, but **which** failure the client reports depends on timing and on the client: a reset, or a response that ended early; `malformedChunk` can fail while the headers are read rather than the body. There is no fault that guarantees a TCP reset or a particular exception. That is why the tests above assert the service's mapped outcome (a `502`, a recovery) and never an exception type.

## What can go wrong

| Symptom | Cause | Fix |
|---|---|---|
| the slow stub does not make the service time out | the service's timeout is longer than `delayMs` | lower the service's timeout for the test, or raise the delay |
| `Mock call count … got 0` for the slow stub | the server records a delayed call only once it has answered, and the service gave up first | don't `verify` a stub the service stops waiting for |
| every dependency call fails in a test about one | the other stubs are missing, so they answer `404` | stub every call the service makes, and add `mock.strict: true` |
| `has both 'response' and 'responses'` | both keys on one stub | use one: a single `response`, or a `responses` list |

The messages for each mistake are in [Mistakes in the definition](./failure-output.md#mistakes-in-the-definition); [Slow and broken dependencies](./mock-interactions.md#slow-and-broken-dependencies) is the reference for `delayMs` and `fault`.
