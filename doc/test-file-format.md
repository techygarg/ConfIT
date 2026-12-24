# Test File Format

ConfIT test definitions live in `.json` or `.yaml` files — no C# required. Each file is a map of test name → test case. Tests run in the order they appear in the file.

```
TestCase/
  01-user-lifecycle.yaml  ← numbered prefix makes execution order explicit
  02-user-errors.yaml
  json-format-reference.json  ← JSON format reference
```

---

## File Structure

A test file at the top level is a mapping of test names to test case objects. A test case holds the keys below; only `api` is required. Keys written `api.…` sit inside the `api` block. `teardown` is the exception: it belongs to the whole file, not to one test. A key ConfIT does not know (`tagz`, `matcher.ignores`) is ignored without an error, so a misspelled key does nothing; `tools/check-testcases.py` warns about it and names the nearest key.

| Field | Required | Description |
|---|---|---|
| `api` | ✅ | The HTTP request to send and the response to assert against |
| `tags` | — | Strings used to filter which tests run — see [Test Filtering](./test-filtering.md) |
| `mock` | — | WireMock stubs registered before the request fires — component tests only; `strict`, and per interaction `responses` and `verify`, see [Mock Interactions](./mock-interactions.md) |
| `depends` | — | Prerequisite test names — test is skipped if any prerequisite did not pass |
| `api.retry` | — | Send again and verify again until the test passes — see [Retry, delays and timeouts](#retry-delays-and-timeouts) |
| `api.delayBeforeMs` / `api.delayAfterMs` | — | Pause before the first attempt / after the test |
| `api.request.timeoutMs` | — | Give up on one attempt after this long |
| `teardown` | — | *(a top-level key of the file, not of a test)* Cleanup steps that run after the file's tests — see [`teardown`](#teardown) |
| `vars` | — | Named values declared once for this test, such as a generated email — see [`vars`](#vars) |

```json
{
  "CreateUser": {
    "tags": ["user", "smoke"],
    "mock": { ... },
    "api":  { ... }
  },
  "GetUserById": {
    "depends": ["CreateUser"],
    "api": { ... }
  }
}
```

Only `api` is required. All other fields are optional.

---

## `api`

The core of every test: what request to send and what response to expect.

### `api.request`

| Field | Required | Description |
|---|---|---|
| `method` | ✅ | HTTP verb — `GET`, `POST`, `PUT`, `PATCH`, `DELETE` |
| `path` | ✅ | Request path. May carry its own query string. Supports `{{varName}}` injection. |
| | | A `body` is sent with POST, PUT and PATCH only; a GET or DELETE goes without one. |
| `body` | — | Inline JSON request body |
| `bodyFromFile` | — | Load request body from a file in `RequestBodyFolder` |
| `override` | — | Deep-merge on top of `bodyFromFile` (per-test variation) |
| `params` | — | Query string parameters as a key/value map. Sent URL-encoded and appended to `path` — see [`params` and the query string](#params-and-the-query-string) |
| `headers` | — | Additional request headers as a key/value map |
| `graphql` | — | Compose a GraphQL request envelope instead of a plain body — see [GraphQL Support](./graphql-support.md) |

```json
"request": {
  "method": "POST",
  "path": "/api/user",
  "body": { "name": "Alice", "email": "alice@example.com", "age": 30 },
  "headers": { "X-Correlation-Id": "test-123" }
}
```

### `api.response`

| Field | Required | Description |
|---|---|---|
| `statusCode` | ✅ | Expected HTTP status code |
| `body` | — | Inline expected response body. Omit it (or write `body: ~`) to expect an **empty** body — see [Empty responses](#empty-responses) |
| `bodyFromFile` | — | Load expected body from a file in `ResponseBodyFolder` |
| `override` | — | Deep-merge on top of `bodyFromFile` (without `bodyFromFile` it does nothing) |
| `bodyText` | — | The exact raw text of a text or XML response — see [Non-JSON responses](#non-json-responses) |
| `headers` | — | Expected response headers, **compared with the response** — see [Response headers](#response-headers) |
| `matcher` | — | Dynamic field handling — see [Matchers and Patterns](./matchers-and-patterns.md) |
| `extract` | — | Capture values for use in later tests — see [Variable Extraction + Injection](./variable-extraction-and-injection.md) |

```json
"response": {
  "statusCode": 201,
  "body": { "name": "Alice", "email": "alice@example.com" },
  "matcher": {
    "semantic": { "id": "greaterThan(0)" },
    "ignore": ["createdAt"]
  },
  "extract": {
    "userId": "$.body.id"
  }
}
```

### Response headers

Every header listed under `api.response.headers` is compared with the response (the status code, headers and body are all checked, and failures are reported together):

```yaml
response:
  statusCode: 201
  headers:
    Location: "/api/user/{{userId}}"      # exact value, after variable injection
    Content-Type: application/json         # no parameters: compared by media type
    X-Powered-By: ~                        # null: the header must be absent
  matcher:
    headers:
      pattern:
        Location: '^/api/user/\d+$'        # validate by shape; replaces the exact comparison for this header
      semantic:
        X-Request-Id: isUuid               # any built-in or registered matcher that works on text
```

- **Names ignore case**, and content headers (`Content-Type`, `Content-Length`) are found like any other header.
- **Several values** are compared joined with `", "`, in the order received. Values are compared exactly as received.
- **`Content-Type`**: an expectation without parameters (`application/json`) matches the media type of `application/json; charset=utf-8`; one with parameters must match in full.
- **A header you do not list is never checked**: `Date`, `Server` and the like cannot fail a test that does not mention them.
- **`matcher.headers.pattern` and `.semantic`** validate a header by shape; a header named there is checked by that rule alone, even if `headers:` also lists it. A rule for a header the response lacks fails as missing. Header values are text, so numeric matchers (`greaterThan`) do not apply.
- `extract` of `$.headers.*` is unchanged: names lower-cased, the first value. An `extract` path must select one value; one that selects several (`items[*].id`) fails naming the variable, the path and the count.

> **Upgrading:** `api.response.headers` was accepted but never compared before. A suite that lists headers it never verified will now fail where those headers differ.

📄 Live example: [`User.IntegrationTests/TestCase/12-response-headers.yaml`](../example/User.IntegrationTests/TestCase/12-response-headers.yaml)

### How `path` joins `api.url`

`path` is resolved against the suite's `api.url` the way a browser resolves a link: a `path` that starts with `/` replaces whatever path `api.url` has. With `url: https://gw.example.com/api/v1`, `path: /users` goes to `https://gw.example.com/users`. To keep a base path, end `api.url` with `/` and write paths without the leading `/` (`url: https://gw.example.com/api/v1/`, `path: users`), or put the whole path in every test.

### `bodyFromFile` and `override`

`bodyFromFile` loads a JSON file from the configured folder and sets it as the body. `override` deep-merges on top — use it to share a base fixture across tests while changing a field or two per test. Two merge rules to know: a `null` in `override` leaves the file's value as it is (it cannot remove or null a field), and an array in `override` is **appended** to the file's array, not swapped for it. To change a list or clear a field, use a separate fixture file or write the body in full. An `override` written without a `bodyFromFile` does nothing: the inline `body` is used as written.

The file name is looked up inside its folder (`RequestBodyFolder` for a request, `ResponseBodyFolder` for an expected or stub response); it may name a subfolder (`users/create.json`), but a name that leaves the folder (`../shared/user.json`) fails the test with an error naming the key. The same holds for `graphql.queryFromFile`. Symbolic links inside the folder are followed.

```json
"request": {
  "method": "POST",
  "path": "/api/user",
  "bodyFromFile": "create-user.json",
  "override": { "email": "different@example.com" }
}
```

📄 Live example: [`User.IntegrationTests/TestCase/04-body-fixtures.yaml` — `CreateUser_WithRequestBodyOverride`](../example/User.IntegrationTests/TestCase/04-body-fixtures.yaml)

A response body can also be a **list**. `body` lists the elements, `bodyFromFile` loads a list, and `override` is deep-merged into **every item** of it, so one override updates all of them:

```yaml
response:
  statusCode: 200
  bodyFromFile: users-array.json
  override:
    age: 20            # applied to each user in the list
```

📄 Live example: [`User.IntegrationTests/TestCase/05-array-responses.yaml`](../example/User.IntegrationTests/TestCase/05-array-responses.yaml)

### `params` and the query string

`params` is sent as the URL query string. ConfIT percent-encodes every key and value and appends them to `path` — after `?`, or after `&` when `path` already carries a query.

```yaml
SearchUser_ByQuery:
  api:
    request:
      method: GET
      path: /api/user/search
      params:
        email: alice@example.com
        minAge: 18
```

The request goes to `/api/user/search?email=alice%40example.com&minAge=18`.

- **Write values as plain text.** Do not encode them yourself: `a&b` is sent as `a%26b`, so a value — including one injected with `{{varName}}` — can never end its own parameter or add another.
- **Only `params` is encoded.** A `{{varName}}` injected into `path` is inserted exactly as written, not percent-encoded, so a value containing `/`, `?` or `#` changes the request path itself.
- **`params` wins over `path`.** A key that appears in both is sent once, with the `params` value. Keys are compared exactly — `Status` and `status` are different keys, so both are sent. Other keys in the `path` query are sent unchanged, ahead of the `params` ones.
- **An empty or null value sends the key with no value** (`flag=`). An empty query value is meaningful in HTTP, and this lets a test send one deliberately. To leave a parameter out, leave the key out.
- **A `#` in `path` ends the request target.** Everything after it is a URL fragment, which is never sent, so params appended after it are not sent either — keep `#` out of `path`.
- Missing or empty `params` leave `path` exactly as written.

On a mock interaction `params` does a different job: it is matched against the query string of the call the service makes, not sent, so ConfIT does not encode it — see [Mock Interactions](./mock-interactions.md).

📄 Live example: [`User.IntegrationTests/TestCase/09-query-params.yaml` — `SearchUser_ByQuery`](../example/User.IntegrationTests/TestCase/09-query-params.yaml)

### Non-JSON responses

The body kind follows the response `Content-Type` (parameters such as `charset` and the case are ignored):

| Content-Type | Kind | `$.body` |
|---|---|---|
| `application/json`, `text/json`, anything `+json` | JSON | the parsed value |
| `application/xml`, `text/xml`, anything `+xml` | XML | the XML converted to JSON (rule below) |
| any other `text/*` | text, unless the body is a JSON object or array, which is JSON | the text, as a string / the parsed value |
| missing, or any other type | JSON if the body parses, otherwise text | the parsed value / the text |

`$.bodyText` holds the **raw response text** for every kind, and `api.response.bodyText` is an exact match against it (whitespace and line endings count; use `matcher.assert` on `$.bodyText` for `contains` or `matches`):

```yaml
response:
  statusCode: 200
  bodyText: OK                  # exact raw text
  body: OK                      # a text body is a string at $.body, so this is the same check
  matcher:
    assert:
      - path: $.bodyText
        contains: O
  extract:
    healthText: $.bodyText      # $.body and $.bodyText can be extracted
```

- An **omitted `body`** on a text or XML response (or a JSON object served as `text/*`) is not compared exactly *when the test states what the text is* (`bodyText`, `matcher.assert` or `matcher.semantic`); a test that states nothing keeps the default for an omitted body, "expect an empty body". On a JSON response an omitted `body` always means empty.
- `body` and `bodyText` may both be given; each is checked and both failures are reported.
- `body: { … }` against a **text** response fails with `a JSON body was expected, but the response was text`.
- `ITestProcessor.After`, the console log and `Verify` receive a JSON token: a string for text, the converted object for XML. `ApiResponseFolder` saves `.txt` for text and `.xml` (the raw XML) for XML, `.json` as before.
- **JSON served as `text/*`** keeps working: an object or array is read as JSON, as many services label JSON `text/plain` or `text/html`. A scalar such as `42` or `true` under `text/*` is text, so `body: "42"` compares text with text.

**XML conversion rule.** The root element is the only key of the object; an element with children is an object; a leaf is its text and **always a string** (`<id>7</id>` is `"7"`); attributes are `@name`; an element that repeats under one parent is an **array**, a single occurrence is an **object** (so assert a collection that may have one element with care, or use `count`/`each` on a path you know repeats); a DOCTYPE is rejected, and the failure says so. An empty element (`<note/>`) is `null`; an element with an attribute and text keeps the text under `#text`:

```xml
<user id="7"><name lang="en">Alice</name><note/></user>
                                                  →  { "user": { "@id": "7", "name": { "@lang": "en", "#text": "Alice" }, "note": null } }
```

```xml
<user><id>7</id><name>Alice</name></user>        →  { "user": { "id": "7", "name": "Alice" } }
<catalog><item><sku>A1</sku></item><item><sku>B2</sku></item></catalog>
                                                  →  { "catalog": { "item": [ { "sku": "A1" }, { "sku": "B2" } ] } }
```

📄 Live example: [`User.IntegrationTests/TestCase/15-non-json-bodies.yaml`](../example/User.IntegrationTests/TestCase/15-non-json-bodies.yaml)

### Empty responses

Leave `body` out to assert that the response has no body — a `204 No Content`, or a `201 Created` that answers with only a `Location` header:

```yaml
DeleteUser:
  api:
    request:
      method: DELETE
      path: /api/user/7
    response:
      statusCode: 204
```

An omitted or `null` `body` means "expect an empty body". A body that is empty or only whitespace counts as empty. ConfIT always checks the status code first, then the body:

- **A response that has a body fails an omitted `body`.** The failure says `expected an empty body` and shows what arrived. Set `body` to assert it — use `body: {}` when matchers claim every field.
- **`body: {}`, or any other body, fails against an empty response.** The failure says `response body was empty`. To expect an empty response, omit `body`.
- **A body that contradicts its content type** (HTML behind `application/json`, malformed XML) fails with `response body is not JSON` (or `is not valid XML`), the response's content type and the start of the text — never with a parser exception. Text and XML responses are asserted as described in [Non-JSON responses](#non-json-responses).
- **`extract` works without a body** for `$.statusCode` and `$.headers[...]`; a `$.body...` path matches nothing and fails.
- Nothing is written to `ApiResponseFolder` for an empty response, and `ITestProcessor.After` receives a JSON null token.

A `204` only proves the status, so follow a delete with a read that proves it happened. See [Reading Failure Output](./failure-output.md#empty-and-non-json-bodies) for the messages.

📄 Live example: [`User.IntegrationTests/TestCase/10-delete-user.yaml` — `DeleteUser`](../example/User.IntegrationTests/TestCase/10-delete-user.yaml)

---

## `graphql`

An alternative to `body` for GraphQL endpoints — declare `query` (or `queryFromFile`) and `variables`, and ConfIT composes the `{ query, variables, operationName }` envelope, defaults `method` to `POST`, and sends it as JSON.

```json
"request": {
  "path": "/graphql",
  "graphql": {
    "query": "query { userById(id: 1) { id name } }"
  }
}
```

📄 Live example: [`User.ComponentTests/TestCase/05-graphql.yaml`](../example/User.ComponentTests/TestCase/05-graphql.yaml)

See [GraphQL Support](./graphql-support.md) for the full reference — field composition rules, `queryFromFile`, mutations with `extract`, and matching GraphQL error arrays.

---

## `mock`

Used in component tests to declare WireMock stubs before the request fires. Omit entirely for integration tests (real services).

### `mock.interactions`

Each interaction declares what incoming request to match and what response to return.

```json
"mock": {
  "interactions": [
    {
      "request": {
        "method": "GET",
        "path": "/api/external/resource",
        "params": { "filter": "active" },
        "headers": { "Accept": "application/json" }
      },
      "response": {
        "statusCode": 200,
        "body": { "isValid": true },
        "headers": { "Content-Type": "application/json" }
      }
    }
  ]
}
```

Mock interactions also support `bodyFromFile` and `override` on both the request and response sides.

Four more fields on a mock response make a stub slow, broken or non-JSON — `delayMs`, `fault` (`emptyResponse` or `malformedChunk`: the connection is dropped), `bodyText` and `contentType` — see [Slow and broken dependencies](./mock-interactions.md#slow-and-broken-dependencies) and [Text and XML stubs](./mock-interactions.md#text-and-xml-stubs); `delayMs`, `fault` and `contentType` belong to mock responses only and are rejected on `api.response`.

Three more keys check and shape what the service does with its dependencies — `responses` (a list served in call order, the last repeating, instead of `response`), `verify` (`count`, or `min` and/or `max`, optionally narrowed by `body` and `headers`) and `mock.strict` (fail on a call no stub matched). They are described, with examples, in [Mock Interactions](./mock-interactions.md#serving-several-responses-in-order--responses).

📄 Live example: [`User.ComponentTests/TestCase/01-user-lifecycle.yaml` — `CreateUser`](../example/User.ComponentTests/TestCase/01-user-lifecycle.yaml)

---

## `tags`

Tag a test with one or more labels. At runtime, `TEST_TAGS` env var filters tests by tag — only tests whose tags intersect the env var value will run. A test without tags runs only when the filter variable is unset or empty: with one set, it is skipped.

```json
"tags": ["smoke", "user"]
```

With `TEST_TAGS` set, a test runs only if one of its tags is listed: a test **without** tags is skipped too. With it unset or empty, every test runs.

See [Test Filtering](./test-filtering.md) for the full reference.

---

## `depends`

Declare prerequisite tests. When any named prerequisite did not pass (failed or was itself skipped), this test is **skipped** — not failed — and the suite summary shows the reason.

```yaml
GetUserById:
  depends:
    - CreateUser
  api:
    # ...
```

```json
"GetUserById": {
  "depends": ["CreateUser"],
  "api": { ... }
}
```

All entries in `depends:` must name tests that exist in the **same file** and appear **earlier** in definition order — forward references are rejected at load time.

See [Test Dependency Graph](./test-dependency-graph.md) for the full reference including cascading skips, load-time validation, and interaction with `extract:`.

---

## `vars`

Declare values once and use them in the request, the expected response and the mock interactions of this test, and in later tests. A var is usually a [generated value](./variable-extraction-and-injection.md#generated-values):

```yaml
CreateUser:
  vars:
    email: "{{$randomEmail}}"
  api:
    request:
      method: POST
      path: /api/user
      body:
        email: "{{email}}"
    response:
      statusCode: 201
      body: {}
      matcher:
        semantic:
          id: greaterThan(0)       # the create call answers { id }

GetUser:
  depends:
    - CreateUser
  api:
    request:
      method: GET
      path: "/api/user/{{CreateUser.email}}"
```

Vars are evaluated in the order written, once per test, and are stored even when the test fails. Another test reads them as `{{Test.var}}`, never by the short name. See [Test Variables](./variable-extraction-and-injection.md#test-variables-vars) for the full rules, including precedence and collisions with `extract`.

📄 Live example: [`User.ComponentTests/TestCase/08-generated-data.yaml`](../example/User.ComponentTests/TestCase/08-generated-data.yaml)

---

## `teardown`

A file can end with a `teardown:` block of cleanup steps, written like tests (step name -> step) and run in order after the file's tests:

```yaml
CreateUser:
  api: ...                          # extracts userId
GetUser:
  depends: [CreateUser]
  api: ...

teardown:
  DeleteUser:
    depends: [CreateUser]
    api:
      request: { method: DELETE, path: "/api/user/{{userId}}" }
      response: { statusCode: 204 }
  GetDeletedUser:
    depends: [DeleteUser]
    api:
      request: { method: GET, path: "/api/user/{{userId}}" }
      response: { statusCode: 404, body: { ... } }
```

- **They run whenever at least one test of the file ran**, passed or failed, and they ignore tag and name filters — the point is that cleanup is not skipped when a test failed or a filter hid it. If every test of the file was skipped, the steps are skipped too ("no test of this file ran").
- **Steps may use** what the file's tests extracted and the `vars` they stored, including from tests that failed (`{{CreateUser.email}}`).
- **A step is skipped, not failed,** when a variable it uses was never defined (the test that creates the data never extracted it, so there is nothing to clean up) or when its own `depends` did not pass. `depends` may name the file's tests and earlier steps.
- **A step that fails** is reported as its own row; earlier results do not change and later steps still run.
- **Clean up after a test that failed by a value it set itself.** A test extracts only when it passes, so when `CreateUser` created the user but failed a later check, `{{userId}}` was never extracted and a step that uses it, or that `depends` on `CreateUser`, is skipped. A value from the test's own `vars` is stored even when it fails, so key the cleanup on that and leave out `depends`:

  ```yaml
  CreateUser:
    vars: { email: "{{$randomEmail}}" }
    api: ...                        # creates the user with {{email}}
  teardown:
    DeleteUserByEmail:
      api:
        request: { method: DELETE, path: "/api/user/by-email/{{CreateUser.email}}" }
        response: { statusCode: 204 }
  ```
- **`teardown` is reserved:** a test cannot be named `teardown`, and loading fails naming the file if one is.
- **A step needs an `api` block and a name no test of the file has** (a step and a test share one namespace); loading fails naming the file and the step otherwise.
- The steps come back from `TestReader` as ordinary 3-column rows after the file's tests, so an existing `[MemberData]` test class runs them with no change.
- For suite-wide setup and teardown see [suite hooks](./suite-setup.md#suite-hooks).

📄 Live example: [`User.IntegrationTests/TestCase/16-teardown-and-hooks.yaml`](../example/User.IntegrationTests/TestCase/16-teardown-and-hooks.yaml)

---

## Retry, delays and timeouts

For work that settles after the call returns (an asynchronous job, a lagging replica), the test's own expectation is the poll condition:

```yaml
PollJob_UntilDone:
  api:
    retry:
      attempts: 5          # total sends, the first included; 1 means no retry
      intervalMs: 100      # wait between a failure and the next send; default 0
    request:
      method: GET
      path: "/api/jobs/{{jobId}}"
      timeoutMs: 2000      # give up on ONE attempt after this long
    response:
      statusCode: 200
      body:
        status: done       # the poll condition: any body, matcher or `assert` expectation works
```

- **What is retried:** a failed verification (status, headers, body, assertions), a transport error, a timeout. Everything the definition alone can get wrong — an undefined `{{variable}}`, an unknown matcher or operator, a `pattern` that is not a valid regular expression, an invalid setting, an unsupported HTTP method — fails once, before the first request, and is never retried. One mistake only a response can show, a `matcher.assert` path that selects several values without `each: true`, ends the test on the attempt that sees it instead of using up the remaining attempts.
- **What happens once:** variable injection, `vars`, mock registration, `ITestProcessor.Before`, `extract`, the saved response, and the result row. `ITestProcessor.After` and the comparison output run once, for the attempt that ended the loop. A test that depends on a retried test sees only its final result.
- **When the attempts run out** the test fails with `Failed after N attempts` and the *last* attempt's failures; a transport error or timeout keeps its own exception type, with the attempt count in the printed output. The request block printed on failure describes the last attempt.
- **`delayBeforeMs`** pauses once, after `Before` and before the first attempt (not before each retry). **`delayAfterMs`** pauses once after the test has finished, passed or failed, so asynchronous work it started can settle before the next test (not for a skipped test or one whose settings were rejected, and not part of the test's reported duration).
- **`timeoutMs`** applies to each attempt on its own; a timed-out attempt counts as an attempt. It may not exceed the HTTP client's own timeout (100 seconds unless you changed `HttpClient.Timeout`): a larger value is a definition error naming both numbers. Without it the client's own timeout applies, as before.
- **Values** are whole numbers: `attempts` ≥ 1, `intervalMs` and the delays ≥ 0, `timeoutMs` ≥ 1. A missing `attempts` under `retry`, or any bad value, fails the test naming its key before a request is sent. `tools/check-testcases.py` reports the same mistakes before the suite runs.
- **One difference from a test without retry:** `After` normally runs before the verification, so a processor that edits the body can change the outcome. In a retried test that passes before its last attempt, `After` runs after the verification that passed it; the last attempt, and every test without `retry`, keep the original order.
- **The total time is yours to bound:** at most `attempts` × (`timeoutMs` + `intervalMs`), plus the delays; ConfIT adds no cap of its own. A mock stub with sequenced responses advances from one attempt to the next.

📄 Live example: [`User.IntegrationTests/TestCase/17-retry-and-timeout.yaml`](../example/User.IntegrationTests/TestCase/17-retry-and-timeout.yaml)

---

## JSON Format

Standard JSON. Test files must be valid JSON — no comments, no trailing commas.

```json
{
  "ShouldReturnNotFound": {
    "api": {
      "request": {
        "method": "GET",
        "path": "/api/user/notexist@test.com"
      },
      "response": {
        "statusCode": 404,
        "body": {
          "error": {
            "status": 404,
            "code": "NotFound",
            "description": "User doesn't exist with email : notexist@test.com"
          }
        }
      }
    }
  }
}
```

📄 Live example: [`User.ComponentTests/TestCase/json-format-reference.json`](../example/User.ComponentTests/TestCase/json-format-reference.json)

---

## YAML Format

The same DSL, written in YAML. ConfIT loads `.yaml` and `.yml` files alongside `.json` — both formats are discovered by `TestReader.GetTestsForAFolder`. The YAML file is converted to the same internal structure before the test pipeline sees it. All matchers, mocks, extractors, and injectors behave identically.

YAML adds two things JSON cannot do:

**Comments** — annotate intent inline.

```yaml
ShouldReturnNotFound:
  # No mock needed — user doesn't exist in the DB
  api:
    request:
      method: GET
      path: /api/user/notexist@test.com
    response:
      statusCode: 404
      body:
        error:
          status: 404
          code: NotFound
          description: "User doesn't exist with email : notexist@test.com"
```

📄 Live example: [`User.ComponentTests/TestCase/02-user-errors.yaml` — `GetUser_NotFoundByEmail`](../example/User.ComponentTests/TestCase/02-user-errors.yaml)

**Anchors and aliases** — define a block once, reference it many times. Use this to avoid repeating identical mock responses across interactions.

```yaml
ShouldCreateUser:
  mock:
    interactions:
        # Define the response body once...
      - request:
          method: GET
          path: /api/demo/alice@example.com
        response:
          statusCode: 200
          body: &validation_ok   # anchor
            isValid: true
        # ...alias it in subsequent interactions
      - request:
          method: GET
          path: /api/demo
          params:
            email: alice@example.com
        response:
          statusCode: 200
          body: *validation_ok   # alias
  api:
    request:
      method: POST
      path: /api/user
      body:
        name: Alice
        email: alice@example.com
        age: 30
    response:
      statusCode: 201
      body: {}
      matcher:
        semantic:
          id: greaterThan(0)
```

The merge key `<<: *name` is not supported: it is read as an ordinary key named `<<`, not merged. Alias a whole value instead.

**Important:** Anchors must be defined within a test case, not at the top level. Top-level keys are treated as test names — a bare anchor entry at the top level would be yielded as a (broken) test case.

YAML scalars map to the same JSON types the DSL expects, and only an **unquoted** scalar is converted:

| You write | You get |
|---|---|
| `30`, `+5` | the number `30`, `5` |
| `010`, `0755` | a leading zero reads the digits as octal: `8`, `493`; `08` and `09` do not load |
| `1.10`, `1e3` | the number `1.1`, `1000.0` (trailing zeros and the spelling are lost) |
| `true`, `True`, `TRUE` (and the `false` spellings) | a boolean; `yes` and `on` stay strings |
| `~`, `null` or nothing after the colon | null |
| `NaN`, `Infinity` | the file does not load (`YAML parse error in '<file>'`) |
| anything else, such as `0x1F` | a string |

Quote a version, a zip code or an id with a leading zero (`"1.10"`, `"010"`) to keep it as written.

📄 Live example: [`User.ComponentTests/TestCase/01-user-lifecycle.yaml` — `CreateUser`](../example/User.ComponentTests/TestCase/01-user-lifecycle.yaml)

---

## Multi-File Suites

When using `TestReader.GetTestsForAFolder`, all `.json`, `.yaml`, and `.yml` files directly in the folder are loaded in **alphabetical order** (a subfolder is not read). Use numeric filename prefixes to make execution order explicit and readable:

```
TestCase/
  01-user-lifecycle.yaml  ← runs first — creates users, extracts IDs
  02-user-errors.yaml     ← runs second — can reference state from 01
  03-response-matchers.yaml
```

**Variable store is shared across files.** Values extracted with `extract:` in file `01` are available for `{{inject}}` in file `02`.

**`depends:` is file-scoped.** The `depends:` field only references tests within the same file. Use alphabetical/numeric ordering to express cross-file sequencing. See [Test Dependency Graph](./test-dependency-graph.md) for the full `depends:` reference.

Tests that form a dependency chain belong in the same file.

**Give every test its own name.** Inside one file a repeated test name is not an error: the last one silently replaces the earlier ones. Two files that use the same name both run, and they share one entry in the variable store.
