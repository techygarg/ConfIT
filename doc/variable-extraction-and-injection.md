# Variable Extraction + Injection

When testing multi-step API flows, later tests often need data produced by earlier ones — an ID returned by a create endpoint, a token from a login call, a resource URL from a redirect. ConfIT provides a declarative way to capture these values and pass them forward without writing any C#.

---

## How It Works

**Extraction** — after a test passes, values are read from the HTTP response using JSONPath expressions and stored under a name you choose.

**Injection** — any subsequent test can reference those values with `{{varName}}` anywhere in its request or expected response definition.

The variable store is shared across all tests in a suite run. Tests within a file execute in definition order, so extraction from an earlier test is always available to a later one.

**Variable names are case-sensitive.** `{{userId}}` and `{{UserId}}` are distinct variables. Whatever name you define in `extract`, use exactly the same casing when injecting. The convention across ConfIT examples is `camelCase` — `userId`, `userEmail`, `requestId`.

Two more sources of values sit beside `extract`: [generators](#generated-values) such as `{{$uuid}}` produce a fresh value each time they are written, and a test's [`vars`](#test-variables-vars) block declares a value once for that test.

---

## Extracting Values

Add an `extract` block inside the `response` section of any test. Each entry maps a variable name to a JSONPath expression.

```json
"ShouldCreateAUser": {
  "api": {
    "request": {
      "method": "POST",
      "path": "/api/user",
      "body": { "name": "Alice", "email": "alice@example.com" }
    },
    "response": {
      "statusCode": 201,
      "body": {},
      "matcher": { "mode": "subset" },
      "extract": {
        "userId":    "$.body.id",
        "userEmail": "$.body.email"
      }
    }
  }
}
```

Extraction only runs when the test **passes**. If assertions fail, the `extract` block is skipped and nothing is stored. In a test with [`api.retry`](./test-file-format.md#retry-delays-and-timeouts) it runs once, on the response of the attempt that passed.

### Source paths

All paths use the unified response model:

| Prefix | What it targets |
|--------|----------------|
| `$.body.*` | JSONPath on the response body |
| `$.headers['header-name']` | Response header (use bracket notation for headers with hyphens) |
| `$.statusCode` | HTTP status code as a number |

Examples:
- `$.body.id` — top-level field
- `$.body.address.city` — nested field
- `$.body.items[0].id` — first element of an array
- `$.headers['x-request-id']` — response header (all header names are lowercased)
- `$.statusCode` — e.g. `201`
- `$.bodyText` — the raw response text of any body kind (what `api.response.bodyText` compares)

A response with no body — a `204`, or a `201` that answers only with a `Location` header — still has a status code and headers, so `$.statusCode` and `$.headers[...]` extract normally. A `$.body...` path matches nothing there and fails the extraction. See [Empty responses](./test-file-format.md#empty-responses).

---

## Injecting Values

Reference a stored variable anywhere in a test using `{{varName}}`:

```json
"ShouldGetUserById": {
  "api": {
    "request": {
      "method": "GET",
      "path": "/api/user/{{userId}}"
    },
    "response": {
      "statusCode": 200,
      "body": {
        "email": "{{userEmail}}"
      }
    }
  }
}
```

### Where injection works

| Location | Example |
|----------|---------|
| Request path | `"path": "/api/user/{{userId}}"` — inserted as written, not percent-encoded |
| Request body | `"body": { "id": "{{userId}}" }` |
| Request headers | `"headers": { "X-User-Id": "{{userId}}" }` |
| Query params | `"params": { "filter": "{{userEmail}}" }` — on `api.request` the value is URL-encoded when the request is sent; a mock interaction's `params` is matched, not sent, and is not encoded |
| Expected response | `body`, `bodyText` and `headers` values: `"body": { "email": "{{userEmail}}" }` |
| Mock request | `path`, `params`, `headers` and `body` of the call the stub matches |
| Mock response | `body`, `bodyText`, `headers` and `contentType`, in `response` and in each `responses` entry: `"body": { "ownerId": "{{userId}}" }` |
| Mock `verify` | `body` and `headers` |
| Matchers | `semantic: { greeting: "contains({{name}})" }`, `pattern: { code: "^{{prefix}}-\\d+$" }`, `matcher.headers`, and the `path` and operands of `assert` entries — the field paths of `semantic` and `pattern` and the header names stay as written |

### Type preservation

Injection is JSON-aware. If the extracted value is a number and the injection target is a JSON body field, the value stays a number — not `"42"`. In string contexts (path, headers, params) all values are converted to string, and a number is written the same way on every machine (`1.5`, never `1,5`). A date is text throughout: an ISO string such as `2026-01-15T10:30:00Z` in a response, a fixture or `vars` is injected exactly as written. Encoding is a separate step that applies only to `api.request.params`: such a value is URL-encoded as part of the query string, so an extracted value containing `&`, `=` or `#` stays inside its own parameter. A value injected into `path` is inserted as written — see [`params` and the query string](./test-file-format.md#params-and-the-query-string).

📄 Live example: [`User.IntegrationTests/TestCase/09-query-params.yaml` — `SearchUser_ByInjectedEmail`](../example/User.IntegrationTests/TestCase/09-query-params.yaml)

---

## Naming and Disambiguation

**Short name** `{{userId}}` — scans all extracted variables. Works when the name is unique across the test run.

**Full prefix** `{{ShouldCreateAUser.userId}}` — direct lookup by test name and variable name. Use this when two different tests extract a variable with the same name.

If two tests have both extracted a variable named `userId` and a third test injects `{{userId}}` (short form), the runner raises an `AmbiguousVariableException` with suggested full-prefix alternatives.

---

## Generated Values

A suite that runs more than once against an environment that keeps its data — QA, staging — cannot create a user with a fixed email: the second run collides with the first. A **generator** is a value that is computed each time the test runs. It is written `{{$name}}` and works everywhere `{{varName}}` does — request path, params, headers and body, the expected response, and mock interactions.

| Generator | Produces | Type as a whole value |
|-----------|----------|-----------------------|
| `{{$uuid}}` | a new UUID | string |
| `{{$now}}` | the current UTC time, ISO 8601 with milliseconds: `2026-11-23T09:30:15.123Z` | string |
| `{{$now(+1d)}}` | the current time plus an offset: a sign, an integer and a unit of `s`, `m`, `h` or `d` (`-2h`, `+30m`) | string |
| `{{$timestamp}}` | the current Unix time in seconds | number |
| `{{$randomInt(a,b)}}` | a random integer from `a` to `b`, both included | number |
| `{{$randomString(n)}}` | `n` random letters and digits | string |
| `{{$randomEmail}}` | a unique address at `example.com`, which satisfies the `isEmail` matcher | string |
| `{{$runId}}` | an identifier that is the same for every use in one process | string |

```yaml
CreateUser:
  api:
    request:
      method: POST
      path: /api/user
      body:
        name: "user-{{$randomString(6)}}"   # a longer string: always text
        email: "{{$randomEmail}}"
        age: "{{$randomInt(18,65)}}"        # the whole value: sent as a number
```

- **Every occurrence is fresh.** Two `{{$uuid}}` in one request differ. To use one generated value in several places, put it in [`vars`](#test-variables-vars).
- **A whole value keeps its type; inside a longer string it is text.** `age: "{{$randomInt(18,65)}}"` sends a JSON number, `"n-{{$randomInt(1,5)}}"` sends a string.
- **`{{$now}}` is a string, not a date.** To assert a response field that carries a time, use the `isIsoDateTime` semantic matcher or a `pattern`; do not compare it with a generated value.
- **`{{$runId}}`** is stable for the whole process and differs between processes. Set the `CONFIT_RUN_ID` environment variable to fix it — for example to the CI run number — so that data created by one pipeline run can be found and cleaned up.
- A name that starts with `$` is always a generator, and it is recognised before any variable lookup. An unknown name, or an argument that cannot be used (`{{$randomInt(5,1)}}`, `{{$randomString(0)}}`), fails the test before the request is sent — see [Error cases](#error-cases).

📄 Live example: [`User.ComponentTests/TestCase/08-generated-data.yaml`](../example/User.ComponentTests/TestCase/08-generated-data.yaml) · [`User.IntegrationTests/TestCase/11-generated-data.yaml`](../example/User.IntegrationTests/TestCase/11-generated-data.yaml)

---

## Test Variables (`vars`)

A `vars` block declares named values once, at the top of a test. They are evaluated in the order written, before anything else in the test is injected, so one var can use an earlier one:

```yaml
CreateUser:
  vars:
    email: "{{$randomEmail}}"
    login: "login-{{$randomString(5)}}"
    display: "{{login}} <{{email}}>"
  mock:
    interactions:
      - request: { method: POST, path: /api/demo, body: { email: "{{email}}" } }
        response: { statusCode: 200, body: { isValid: true } }
  api:
    request:
      method: POST
      path: /api/user
      body: { name: "{{login}}", email: "{{email}}", age: 30 }
    response:
      statusCode: 201
      body: {}
      matcher:
        semantic:
          id: greaterThan(0)       # the create call answers { id }
```

The same `email` reaches the mock, the request and, if the response echoes it, the expected response — that is what a generator on its own cannot do.

- **Later tests read them as `{{Test.var}}`**, for example `{{CreateUser.email}}`. They are never reachable by the short name, so they cannot make a short `extract` name ambiguous. Add `depends: [CreateUser]` to a test that reads them, the same as for `extract`.
- **A test's own var wins** over a same-named variable another test extracted: inside `CreateUser`, `{{id}}` is its own `id`.
- **They are stored even when the test fails**, unlike `extract`, which only runs when the test passes. A later test that reads `{{CreateUser.email}}` — a cleanup step, for instance — still finds the value.
- **A name is defined once per test.** A var and an `extract` entry with the same name fail with `VariableCollisionException` before the request is sent. A name written twice inside `vars` is not detected: like any repeated key in a test file, the last one silently replaces the first, so keep the names distinct.

---

## Environment Variables

Use `${VAR_NAME}` (dollar-brace syntax) to inject static values from the process environment:

```json
"headers": { "Authorization": "Bearer ${API_TOKEN}" }
```

`${...}` and `{{...}}` are distinct namespaces and resolve at different times:
- `${VAR}` — read from the process environment when the test runs, wherever a `{{...}}` may stand in a test file. A variable that is not set fails that test with `Environment variable '${VAR}' is not set.` (a teardown step is skipped instead). In `suite.config.yaml` it is resolved when the file is loaded — see [Suite setup](./suite-setup.md#env_var-interpolation)
- `{{varName}}` and `{{Test.var}}` — resolved from extracted values and the test's `vars` at execution time (dynamic)
- `{{$generator}}` — computed at execution time, once per occurrence

---

## Working Examples

### Component tests

`example/User.ComponentTests/TestCase/01-user-lifecycle.yaml` demonstrates a three-test chain:

1. **`CreateUser`** — creates a user, extracts `userId` from the `201` response body.
2. **`GetUserById`** — injects `{{userId}}` into the path; declares `depends: [CreateUser]` so it skips cleanly when the create fails rather than erroring on the missing variable.
3. **`GetUserByEmail`** — a GET by a fixed email; it declares `depends: [CreateUser]` too (the user it reads is the one `CreateUser` made) but injects nothing.

```yaml
CreateUser:
  api:
    response:
      statusCode: 201
      body: {}                     # fields the matcher below claims leave the comparison; a JSON reply needs a body
      extract:
        userId: $.body.id
      matcher:
        semantic:
          id: greaterThan(0)

GetUserById:
  depends:
    - CreateUser
  api:
    request:
      method: GET
      path: "/api/user/{{userId}}"
    response:
      statusCode: 200
      body:
        name: test
        email: test@test.com
        age: 10
      matcher:
        ignore:
          - id
```

📄 Live example: [`User.ComponentTests/TestCase/01-user-lifecycle.yaml`](../example/User.ComponentTests/TestCase/01-user-lifecycle.yaml)

### Integration tests

`example/User.IntegrationTests/TestCase/01-user-lifecycle.yaml` uses the same pattern against a real running service. `GetUserById` and `GetUserByEmail` both declare `depends: [CreateUser]`; only `GetUserById` injects `{{userId}}`, without any C# processor code.

📄 Live example: [`User.IntegrationTests/TestCase/01-user-lifecycle.yaml`](../example/User.IntegrationTests/TestCase/01-user-lifecycle.yaml)

---

## Error Cases

| Situation | Error raised |
|-----------|-------------|
| `{{userId}}` referenced but no test has extracted it yet | `UndefinedVariableException` — says the test that extracts it must run before, and lists the variable names that do exist (`Known variables: ...`) |
| Same short name extracted by two different tests and used without a prefix | `AmbiguousVariableException` — suggests `{{TestName.userId}}` |
| A test name that runs twice in one run (a second test class, or a second file with the same name) extracts a variable it already stored | `VariableCollisionException` — give the tests distinct names. A name written twice inside one `extract` is not detected: the last entry replaces the first |
| The same name in both `vars` and `extract` of one test | `VariableCollisionException` |
| `{{$uuidd}}` — a `$name` that is not a generator | `InvalidGeneratorException` — names the generator and lists the supported ones; the request is not sent |
| A generator argument that cannot be used: `{{$randomInt(5,1)}}`, `{{$randomString(0)}}`, `{{$now(1d)}}` | `InvalidGeneratorException` — names the generator and states the problem |
| `{{OtherTest.email}}` where `OtherTest` has no such var, or `{{email}}` for another test's var | `UndefinedVariableException` |
| `${ENV_VAR}` referenced but the environment variable is not set | `UndefinedVariableException` — check your environment |

---

## ITestProcessor — The Previous Approach

Before variable extraction was available, the same cross-test data flow was achieved by implementing `ITestProcessor` and `ITestProcessorFactory` in C#:

```csharp
public class ShouldGetUserByIdProcessor : ITestProcessor
{
    private readonly SuiteConfig _config;

    public ShouldGetUserByIdProcessor(SuiteConfig config) => _config = config;

    public void Before(TestApi testApi)
    {
        // Read the saved response from the create test and inject the ID manually
        var json = "ShouldCreateAUser".ReadJsonResponse(_config.ApiResponseFolder);
        testApi.Request.Path = $"/api/user/{json["id"]}";
    }

    public void After(TestApi testApi, JToken actualResponse) { }
}
```

This required:
- A C# class per test that needed dynamic data
- A factory to map test names to processors
- Wiring through `TestSuiteFixture`

**`ITestProcessor` is still available** for scenarios that genuinely need code — computing request signatures, side effects, complex conditional logic. For straightforward data flow between tests, the declarative `extract` + `{{inject}}` approach replaces it entirely.

---

## Related: Test Dependency Graph

`extract:` and `depends:` are designed to work together. When `CreateUser` fails, its `extract` block never runs — meaning `{{userId}}` is never set. Without `depends:`, `GetUserById` then fails with `UndefinedVariableException`, which obscures the actual root cause.

Declaring `depends: [CreateUser]` on `GetUserById` short-circuits this: the test is skipped with a clear reason rather than failing confusingly.

See [Test Dependency Graph](./test-dependency-graph.md) for the full reference.
