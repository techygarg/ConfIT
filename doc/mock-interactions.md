# Mock Interactions

Component tests run the service under test in-process, but real services still call external dependencies. Without a way to stand in for those dependencies, the test would fail the moment it hits a live HTTP call. **Mock interactions** let you declare what those outbound calls look like and what each one should return — all inside the test definition file, without writing a line of C#.

Under the hood ConfIT uses WireMock.Net. Each test gets its own server on `mock.url`, started with the test's class instance, and ConfIT registers your declared interactions on it as stubs. When the service makes an outbound request that matches a stub, WireMock returns the configured response. When the test ends, the server stops (a class that overrides `Dispose` must call `base.Dispose()`). Two test classes that share `mock.url` must not run in parallel; see [Several test classes in one run](./suite-setup.md#several-test-classes-in-one-run).

---

## When to use mocks

Use the `mock` section in **component tests only**. Integration tests run against real services — the `mock` section should be omitted entirely and WireMock is not involved.

If a component test's service makes no outbound HTTP calls, you can omit `mock` from that test too. It is always optional.

---

## Structure

The `mock` key sits at the top level of a test, alongside `api`. It holds the array `interactions` and, optionally, `strict` (see [`mock.strict`](#strict--fail-on-a-call-no-stub-matched)). Each entry in the array declares one stubbed exchange: a **request** to match and a **response** to return.

```json
{
  "ShouldDoSomething": {
    "mock": {
      "interactions": [
        {
          "request": {
            "method": "GET",
            "path": "/api/dependency/resource"
          },
          "response": {
            "statusCode": 200,
            "body": { "result": "ok" }
          }
        }
      ]
    },
    "api": {
      "request": { "method": "POST", "path": "/api/service/action" },
      "response": { "statusCode": 201 }
    }
  }
}
```

The order of interactions in the array does not matter — WireMock matches each inbound request against all registered stubs simultaneously.

---

## Request matching

The `request` object inside each interaction describes the inbound call that WireMock should match. All fields are optional except `method` (unless `graphql` is given, which sets `POST`) and `path`.

| Field | Type | Description |
|---|---|---|
| `method` | string | HTTP method — `GET`, `POST`, `PUT`, `PATCH`, or `DELETE` |
| `graphql` | object | A GraphQL query written the way [`api.request` takes it](./graphql-support.md#mocking-a-graphql-dependency); it becomes the matched `body` and sets the method to `POST` when none is given |
| `override` | object | Deep-merge on top of a request `bodyFromFile` |
| `path` | string | URL path, case-sensitive. A `*` in it is a wildcard and also matches across `/`. A query written here (`/api/demo?email=a@b.c`) is matched as `params` (a key in both takes the `params` value; a repeated key is an error) |
| `params` | object | Query string parameters — key/value pairs; names and values are matched exactly, case-sensitive, with no wildcard. A call may carry other parameters too |
| `headers` | object | Request headers — key/value pairs; values are matched exactly and case-sensitive, with no wildcard. A call may carry other headers too. Write a header **name** as the service sends it: a stub's header name is case-sensitive (a `verify.headers` name is not) |
| `body` | object | Request body — the call's whole body must equal it (key order aside): a field the call has and the stub lacks, a name or value in different case, or a number written as text, is no match; two spellings of one instant are the same. Omit `body` to accept any |
| `bodyFromFile` | string | Load the match body from a file — see [test-file-format.md](./test-file-format.md) |

**`method` and `path` are required** (a `graphql` request gets `POST` when it has no `method`); an interaction without them fails the test before the request. All other fields narrow the match further — WireMock only fires the stub when every declared field matches the incoming request.

**Example — match on path and query parameter:**

```json
{
  "request": {
    "method": "GET",
    "path": "/api/demo",
    "params": { "email": "test@test.com" }
  },
  "response": {
    "statusCode": 200,
    "body": { "isValid": true }
  }
}
```

**Example — match on path and request body:**

```json
{
  "request": {
    "method": "POST",
    "path": "/api/demo",
    "body": { "email": "test@test.com" }
  },
  "response": {
    "statusCode": 200,
    "body": { "isValid": true }
  }
}
```

📄 Live example: [`User.ComponentTests/TestCase/01-user-lifecycle.yaml` — `CreateUser`](../example/User.ComponentTests/TestCase/01-user-lifecycle.yaml)

---

## Response definition

The `response` object declares what WireMock returns when the request matches.

| Field | Type | Description |
|---|---|---|
| `statusCode` | integer | HTTP status code to return. Required unless `fault` is set; the library does not check it, and a stub without one has no usable status |
| `body` | object | Response body as inline JSON |
| `bodyFromFile` | string | Load the response body from a file — see [test-file-format.md](./test-file-format.md) |
| `override` | object | Deep-merge on top of `bodyFromFile` — see [test-file-format.md](./test-file-format.md) |
| `headers` | object | Additional response headers to include |
| `bodyText` | string | A text or XML body, sent as written — see [Text and XML stubs](#text-and-xml-stubs) |
| `contentType` | string | The stub's `Content-Type` — see [Text and XML stubs](#text-and-xml-stubs) |
| `delayMs` | integer | Wait this many milliseconds before answering — see [Slow and broken dependencies](#slow-and-broken-dependencies) |
| `fault` | string | Drop the connection instead of answering: `emptyResponse` or `malformedChunk` |

The `Content-Type` is `contentType` when set, otherwise the one in the stub's own `headers`, otherwise `application/json` — so every JSON stub is unchanged, and a stub is never forced to JSON against its own header. Setting both `contentType` and a `Content-Type` header is an error.

**Example — return a specific status with a body and custom header:**

```json
{
  "request": {
    "method": "GET",
    "path": "/api/dependency/resource"
  },
  "response": {
    "statusCode": 200,
    "body": { "data": "value" },
    "headers": { "X-Source": "mock" }
  }
}
```

📄 Live example: [`User.ComponentTests/TestCase/01-user-lifecycle.yaml` — `CreateUser`](../example/User.ComponentTests/TestCase/01-user-lifecycle.yaml)

---

## Slow and broken dependencies

A dependency that never fails or slows down is not the dependency you have. Two fields on a mock response (a stub's `response`, or an entry of `responses`) make a stub behave like the real thing on a bad day:

```yaml
- request: { method: GET, path: /api/demo }
  response:
    statusCode: 200
    delayMs: 1500            # answer after 1.5 s
- request: { method: GET, path: /api/other }
  response:
    fault: emptyResponse     # drop the connection before any byte of a response
- request: { method: GET, path: /api/cut }
  response:
    fault: malformedChunk    # send the start of a response, then drop the connection
```

- **`delayMs`** waits that long from receiving the request until the response starts; `0` or absent adds nothing. A delay also applies to a `fault` (slow, then dropped). Use it with the service's own timeout: a stub slower than the timeout shows what the service does when it gives up.
- **`fault: emptyResponse`** drops the connection before any byte of a response; **`fault: malformedChunk`** sends the status line and the start of the body, then drops it. Either way the service's HTTP client reports a **failed call**, not a response, which is the path a timeout-and-fallback or error-mapping branch takes. A faulted call needs no `statusCode`, and `fault` cannot be combined with `body` or `bodyText`.
- **What the client sees:** both faults abort the connection from the server side, so the call fails, but which failure the client reports depends on timing and on the client (for .NET an `HttpRequestException`, or an `IOException` while the body is read). A connection reset can reach the client before the start of the response does, so `malformedChunk` may fail while the headers are read rather than the body. There is no separate fault that guarantees a TCP reset or a particular exception; write the service's test against the *outcome* (a 502, a fallback), not the exception. WireMock.Net 2.8's own fault types were not used: they answer a normal `200` (an empty body, or garbage bytes), so a service would handle them as responses; ConfIT aborts the connection itself.
- A faulted or delayed call is still counted by [`verify`](#checking-what-the-service-called--verify) and by `strict` mode, except that the server records a *delayed* call only once it has answered, so a test that gives up before then should not `verify` that stub.
- Both work inside `responses`: a sequence can be slow and then fast, or faulty and then healthy, which is how a dependency that fails once and recovers is written.
- `delayMs` below 0, an unsupported `fault` (the error names the supported ones), `fault` with a body, and `body` together with `bodyText` fail the test before any request, naming the interaction. `delayMs`, `fault` and `contentType` belong to mock responses only: on `api.response` they fail the test with an error naming the field (`bodyText` is valid there; it states the text the service must send).

📄 Live example: [`User.ComponentTests/TestCase/16-mock-faults.yaml`](../example/User.ComponentTests/TestCase/16-mock-faults.yaml) — `CreateUser_DependencyTooSlow`, `CreateUser_DependencyKeepsDroppingTheConnection` and `CreateUser_DependencyDropsOnceThenRecovers`

## Text and XML stubs

A stub answers JSON unless told otherwise. For a dependency that answers with plain text or XML, give the text as `bodyText` and its type as `contentType`:

```yaml
- request: { method: GET, path: /api/health }
  response:
    statusCode: 200
    contentType: text/plain
    bodyText: OK                       # sent as OK, not as the JSON string "OK"
- request: { method: GET, path: /api/user/7 }
  response:
    statusCode: 200
    contentType: application/xml
    bodyText: "<user><id>7</id></user>"
```

- `bodyText` is sent as written and takes `{{variables}}` like any mock body. A stub has one body: `body` and `bodyText` together is an error.
- Set `contentType` whenever you use `bodyText`: without it the stub is served as `application/json`, like every stub that sets no type.
- Setting the type through `headers: { Content-Type: text/csv }` works too, and is no longer overwritten with JSON.

📄 Live example: [`User.ComponentTests/TestCase/16-mock-faults.yaml`](../example/User.ComponentTests/TestCase/16-mock-faults.yaml) (also run against the service as a real process in [`User.ComponentTests.AppLauncher/TestCase/05-mock-faults.yaml`](../example/User.ComponentTests.AppLauncher/TestCase/05-mock-faults.yaml))

## Serving several responses in order — `responses`

A stub that always answers the same way cannot exercise a service's retry or fallback logic. Give an interaction `responses` instead of `response`: a list, served in call order, where the **last entry repeats** once the list is used up.

```yaml
- request:
    method: GET
    path: "/api/demo/{{email}}"
  responses:
    - statusCode: 500                  # the first call: the dependency fails
    - statusCode: 200                  # every call after: it recovers
      body:
        isValid: true
```

- Each entry has the same fields as `response`, including `bodyFromFile`, `override`, `headers` and `{{variables}}`.
- Two interactions with `responses` advance independently, and a test always starts at the first entry: the position resets with the mock server before every test.
- An interaction has **either** `response` **or** `responses`; both, or an empty list, fail the test before any request is sent, naming the interaction.

📄 Live example: [`User.ComponentTests/TestCase/15-mock-verification.yaml`](../example/User.ComponentTests/TestCase/15-mock-verification.yaml) — `CreateUser_DependencyFailsOnce` (a 500 then a 200 from one stub)

## Checking what the service called — `verify`

A component test normally asserts what the service *answered*. `verify` asserts what it *did*: how many times it called a stub.

```yaml
- request: { method: GET, path: /api/demo/a@b.c }
  responses: [ { statusCode: 500 }, { statusCode: 200, body: { isValid: true } } ]
  verify:
    count: 2                    # exactly twice; 0 means "never called"
- request: { method: POST, path: /api/demo }
  response: { statusCode: 200, body: { isValid: true } }
  verify:
    min: 1                      # a range: min and/or max
    max: 3
    body:                       # count only calls that carried this body …
      email: a@b.c
    headers:                    # … and these headers
      X-Tenant: blue
```

- Give `count`, **or** `min` and/or `max` — not both kinds, and at least one. A stub with no `verify` is never checked for how often it was called.
- `body` and `headers` narrow *which calls are counted*: only calls that matched the stub **and** carry them (the body is matched the same way a stub's request body is). The stub can answer many calls while the test asserts how many carried a particular body.
- A wrong count fails the test with the stub named and both numbers: `Mock call count for GET /api/demo: expected 2 calls, got 1`. The mock checks join the status, header and body failures in the **one** failure list, so a single run reports everything wrong.
- The checks run **once, after the last attempt**: with [`api.retry`](./test-file-format.md#retry-delays-and-timeouts) the calls of every attempt are counted together, so a retry can never be used to reach a `verify` count.
- `verify` and `strict` need the suite's mock server to record the calls. In a suite without one (no `mock.url`), a test that uses either fails before its request: `CreateUser: verify checks the calls the service makes, but the suite has no mock server to record them; …`. Plain stubs are still ignored there, as before; `tools/check-testcases.py` reports any `mock:` block in such a suite.

📄 Live example: [`User.ComponentTests/TestCase/15-mock-verification.yaml`](../example/User.ComponentTests/TestCase/15-mock-verification.yaml) — `CreateUser_VerifyCountRestrictedToABody`

## `strict` — fail on a call no stub matched

```yaml
mock:
  strict: true
  interactions:
    - request: { method: GET, path: /api/demo }
      response: { statusCode: 200, body: { isValid: true } }
```

With `strict: true` any outbound request that matches **no** stub fails the test, listing the request (method, path and query, with a count when it repeats) and naming the **closest stub**: `Unmatched outbound request: GET /api/other?x=1 — closest stub: GET /api/demo`. A request that matches a stub's path but not its method, query, headers or body is unmatched too, which is how a typo in a stub shows up.

- Strict mode does not make an *uncalled* stub fail; use `verify` with a count for that.
- It applies only to a test that has a `mock:` block. A test with no `mock:` block keeps the behaviour in [What happens when no mock matches](#what-happens-when-no-mock-matches).

📄 Live example: [`User.ComponentTests/TestCase/15-mock-verification.yaml`](../example/User.ComponentTests/TestCase/15-mock-verification.yaml) (also run as a real process in [`User.ComponentTests.AppLauncher/TestCase/04-mock-verification.yaml`](../example/User.ComponentTests.AppLauncher/TestCase/04-mock-verification.yaml))

---

## `bodyFromFile` for mocks

Both the request `body` and the response `body` in a mock interaction can be loaded from a file using `bodyFromFile`. The mechanics are identical to the `api` section — the filename is resolved against the folder configured in `SuiteConfig`. The `override` field merges on top of the loaded body after the file is read.

See [test-file-format.md](./test-file-format.md) for the full `bodyFromFile` and `override` reference.

---

## Multiple interactions

One test can declare as many interactions as the service needs. This is the common case: a service that calls three downstream endpoints before responding will need three stub entries.

Each interaction is independent. WireMock matches each inbound request against all registered stubs and selects a matching one. If the same outbound endpoint is called more than once, WireMock reuses the same stub for every call.

**Example — three interactions for a single user-creation flow:**

```json
{
  "ShouldCreateAUser": {
    "mock": {
      "interactions": [
        {
          "request": {
            "method": "GET",
            "path": "/api/demo/test@test.com"
          },
          "response": {
            "statusCode": 200,
            "body": { "isValid": true }
          }
        },
        {
          "request": {
            "method": "GET",
            "path": "/api/demo",
            "params": { "email": "test@test.com" }
          },
          "response": {
            "statusCode": 200,
            "body": { "isValid": true }
          }
        },
        {
          "request": {
            "method": "POST",
            "path": "/api/demo",
            "body": { "email": "test@test.com" }
          },
          "response": {
            "statusCode": 200,
            "body": { "isValid": true }
          }
        }
      ]
    },
    "api": {
      "request": {
        "method": "POST",
        "path": "/api/user",
        "body": { "name": "test", "email": "test@test.com", "age": 10 }
      },
      "response": {
        "statusCode": 201,
        "body": { "id": 1 }
      }
    }
  }
}
```

📄 Live example: [`User.ComponentTests/TestCase/01-user-lifecycle.yaml` — `CreateUser`](../example/User.ComponentTests/TestCase/01-user-lifecycle.yaml)

---

## YAML anchor reuse

When several interactions return the same response body, repeating it verbatim is noisy and fragile. In YAML test files, **anchors** (`&`) and **aliases** (`*`) solve this: define the value once on the first interaction, then reference it on the rest.

```yaml
ShouldCreateUser_InYamlFormat:
  mock:
    interactions:
      - request:
          method: GET
          path: /api/demo/yaml@test.com
        response:
          statusCode: 200
          body: &valid_body      # anchor — define the value here
            isValid: true

      - request:
          method: GET
          path: /api/demo
          params:
            email: yaml@test.com
        response:
          statusCode: 200
          body: *valid_body      # alias — reuse the same value

      - request:
          method: POST
          path: /api/demo
          body:
            email: yaml@test.com
        response:
          statusCode: 200
          body: *valid_body      # alias again
```

The anchor name (`valid_body`) is local to the file — it never appears in the parsed test data. Any value can be anchored: a response body, a full `response` block, or an entire `interaction` entry.

The merge key `<<: *name` is not supported: it is read as an ordinary key named `<<` and not merged, so repeat the fields that differ or alias a whole value.

This is the primary reason to prefer YAML when a test has several interactions sharing a common response.

📄 Live example (YAML with anchor reuse): [`User.ComponentTests/TestCase/01-user-lifecycle.yaml` — `CreateUser`](../example/User.ComponentTests/TestCase/01-user-lifecycle.yaml)

---

## What happens when no mock matches

If the service makes an outbound call that does not match any declared interaction, WireMock returns a `404` response whose body is `{"Status":"No matching mapping found"}`. The service will handle that response however it is coded — but in most cases the test will fail on the `api.response` assertion, reporting an unexpected status code or body. To make an undeclared call fail the test directly, with the call named, set [`mock.strict`](#strict--fail-on-a-call-no-stub-matched).

This is the intended behaviour: an unmatched call surfaces immediately as a test failure rather than silently passing or hanging. To diagnose it, set `enableLogs` on the `mock:` block — WireMock will print each incoming request and whether it matched a stub.

```yaml
component:
  mock:
    url: http://localhost:8888
    enableLogs: true
```

### Discovering what a service calls

The same switch turns an unknown dependency surface into a listing. Write the test with **no** `mock` block, turn logging on, and run it — every outbound call comes back `404` and is logged:

```
[Warn] : HttpStatusCode set to 404 : No matching mapping found
    "Path": "/api/demo/test@test.com",
    "Url": "http://localhost:8888/api/demo/test@test.com",
    "Status": "No matching mapping found"
```

Each unmatched entry is one outbound call, with its method, path, query and body — enough to write the interactions from. This works whatever language the service under test is written in, because it observes HTTP rather than code, which makes it the practical way to build mocks for an [AppLauncher](./app-launcher.md) suite.

**Ignore the test's pass/fail during this loop and read the log.** A test can pass with every mock missing: the unmatched `404`s make the service take its dependency-failure path, which may be exactly the error the test expected.

---

## Quick reference

| Field | Where | Required | Description |
|---|---|---|---|
| `mock.interactions` | test root | — | Array of stub entries |
| `request.method` | interaction | yes | HTTP method to match |
| `request.path` | interaction | yes | Exact path to match |
| `request.params` | interaction | no | Query parameters to match (all exact) |
| `request.headers` | interaction | no | Request headers to match (all exact) |
| `request.body` | interaction | no | Request body to match (structural) |
| `request.bodyFromFile` | interaction | no | Load match body from file |
| `response.statusCode` | interaction | yes | Status code to return |
| `response.body` | interaction | no | Response body to return |
| `response.bodyFromFile` | interaction | no | Load response body from file |
| `response.override` | interaction | no | Merge on top of `bodyFromFile` |
| `response.headers` | interaction | no | Additional headers to return |
| `responses` | interaction | no | Instead of `response`: a list served in call order, the last repeating |
| `verify.count` / `min` / `max` | interaction | no | How many times the service must have called the stub |
| `verify.body` / `headers` | interaction | no | Count only calls carrying these |
| `mock.strict` | mock | no | Fail the test on any call no stub matched |
| `delayMs` | response | no | Wait before answering, in milliseconds |
| `fault` | response | no | `emptyResponse` or `malformedChunk`: drop the connection |
| `bodyText` / `contentType` | response | no | A text or XML body and its `Content-Type` |
