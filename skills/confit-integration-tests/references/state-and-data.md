# State and Test Data

The thing that breaks black-box suites. A component suite gets a fresh process and an empty
database every run; a deployed environment remembers everything the last run did.

**The characteristic bug: the suite passes the first time and fails the second.** A `CreateUser`
with a hardcoded email succeeds on run 1 and collides on a uniqueness constraint on run 2 — and
the failure looks like a bug in the service, not in the test.

---

## Make created data unique per run — generators and `vars`

A generator in a test definition is computed each time the test runs, so the second run creates
different records instead of colliding with the first. Declare the value once in `vars` when the
request, the expected response and later tests must all see the same one:

```yaml
CreateOrder:
  tags: [orders, smoke, rerunnable]
  vars:
    email: "qa-{{$runId}}-{{$randomString(6)}}@example.com"
  api:
    request:
      method: POST
      path: /api/order
      body:
        reference: "qa-{{$runId}}-{{$randomInt(1000,9999)}}"
        email: "{{email}}"
    response:
      statusCode: 201
      body:
        email: "{{email}}"
      extract:
        orderId: $.body.id
      matcher:
        semantic:
          id: isNotNull
        ignore:
          - reference
```

The generators are `{{$uuid}}`, `{{$now}}` / `{{$now(+1d)}}`, `{{$timestamp}}`,
`{{$randomInt(a,b)}}`, `{{$randomString(n)}}`, `{{$randomEmail}}` (an `@example.com` address) and
`{{$runId}}`. Every occurrence is fresh except `{{$runId}}`, which is the same for the whole run.
Another test reads a var as `{{CreateOrder.email}}`. A generator that is a whole value keeps its
type (`$randomInt`, `$timestamp` are numbers); `$now` is a string, so assert a time in a response
with `isIsoDateTime`, not against a generated value.

`{{$runId}}` differs on every process start. To make it identifiable — everything the suite created
is greppable by run, which matters when someone has to clean up a shared environment by hand — set it
from whatever the runner already has:

```bash
CONFIT_RUN_ID=$GITHUB_RUN_ID dotnet test   # CI
CONFIT_RUN_ID=$(date +%s) dotnet test      # locally
```

`${ENV_VAR}` interpolation is still there for values that must come from outside, such as a
tenant name or a secret; an unset variable fails loudly at the point the test runs.

Tag the tests that are safe to run twice `rerunnable` and run them again after the first pass, as
`make integration` does for the example suite (`TEST_TAGS=rerunnable`). A suite that passes twice
against the same environment has proved its data really is unique.

## Cleanup — `teardown:` and suite hooks

Two declarative tools, no C#:

**A file's `teardown:` steps** run after the file's tests whenever at least one of them ran, passed or failed,
whatever the tag or name filter says. Steps are written like tests (name -> step), in order:

```yaml
CreateOrder:
  api: ...            # extracts orderId
GetOrder:
  depends: [CreateOrder]
  api: ...

teardown:
  DeleteOrder:
    depends: [CreateOrder]
    api:
      request: { method: DELETE, path: "/api/order/{{orderId}}" }
      response: { statusCode: 204 }       # a 204 needs no body
  GetOrder_AfterDelete:
    depends: [DeleteOrder]
    api:
      request: { method: GET, path: "/api/order/{{orderId}}" }
      response: { statusCode: 404, body: { ... } }   # proves the delete happened
```

- A step whose variable was never extracted (the create failed before extracting) is **skipped**, not failed; so is one
  whose own `depends` did not pass.
- A step that fails is its own failed row; the file's test results are unchanged and later steps still run.
- If every test of the file was skipped, the steps do not run.
- `teardown` is a reserved top-level key; a test cannot be named `teardown`.

**Suite hooks** create and remove data the whole suite needs. `hooks.setup` and `hooks.teardown` in
`suite.config.yaml` (under the `integration` environment or `component`) name DSL files outside `TestCase/`
(for example `Hooks/setup.yaml`). Setup runs before the first test, teardown when the suite is disposed, before
the summary and while the service is still up; values extracted by setup are ordinary variables for tests and
teardown. A failed setup step stops the suite from starting and names the step. Hook files must reach the output
folder: list their folder in `ConfITTestFolders` (`TestCase;Hooks`) or add `<None Update>` entries. Only suites
created by `SuiteBootstrapper` run hooks. See `User.IntegrationTests/Hooks/` and `16-teardown-and-hooks.yaml`.

What `teardown` cannot do: it does not run if the process is killed outright, so unique, run-tagged data still limits
the damage, and it has no non-HTTP cleanup (database scripts, queue purges).

Where the environment offers a bulk cleanup endpoint, a single trailing call scoped to
`{{$runId}}` beats one delete per entity.

## Read-only and shared environments

ConfIT has no read-only mode: `POST` and `DELETE` behave identically in every environment. If a
suite must be safe against a production-like target, that is a discipline in the test definitions
— tag write tests separately and run only reads there:

```bash
TEST_TAGS=readonly dotnet test
```

Make that split explicit when proposing the matrix; do not assume a QA URL is safe to write to.

## Assertions against data you do not control

Prefer what the contract guarantees over what the environment happens to hold:

| Instead of | Use |
|---|---|
| `hasLength(3)` on a collection | `isNotEmpty`, or a `greaterThan` bound |
| an exact `id` | `isUuid` / `isNotNull` / `greaterThan(0)` |
| an exact `createdAt` | `isIsoDateTime` |
| an exact total or count | `greaterThan(0)` |
| a full list body | assert the shape of one known item you created this run |

The best expected body in this mode is one built from a **response you actually captured**, then
loosened where values are volatile.

---

## Eventual consistency — poll with `api.retry`

When the state you assert on settles after the call (an asynchronous job, a replica that lags the write), let the test poll instead of adding a sleep: its own expectation is the condition.

```yaml
WaitForJob:
  api:
    retry:
      attempts: 10        # total sends
      intervalMs: 500
    request:
      method: GET
      path: "/api/jobs/{{jobId}}"
      timeoutMs: 3000     # per attempt
    response:
      statusCode: 200
      body: { status: done }
```

A failed verification, a transport error and a timeout are retried; a mistake in the definition is not. When the attempts run out the failure says `Failed after N attempts` and shows the last one. `delayBeforeMs` / `delayAfterMs` on `api` are for the rare fixed pause. Keep `attempts` × (`timeoutMs` + `intervalMs`) well under the pipeline's own time limit; ConfIT sets no overall cap. See `User.IntegrationTests/TestCase/17-retry-and-timeout.yaml`.

## What ConfIT does not support

Verified against the library. Do not design a suite around any of these.

| Capability | Supported | What to do instead |
|---|---|---|
| per-test teardown | **no** | a file's `teardown:` runs after the file, above |
| per-attempt retry on a chosen status | **no** | `api.retry` re-sends until the whole verification passes; there is no status-only filter |
| read-only guard | **no** | tag-based separation, above |
| latency assertions | **no** | durations appear in the summary but cannot be asserted |
| parallel execution controls | **no** | only "sequential within a file" is guaranteed |

Two traps:

- **`timeoutSeconds` is not a request timeout.** It exists only under `startup.readiness`, for
  AppLauncher process startup — a component-mode concern that does not apply here at all.
- **`ITestProcessor.After` is not a `finally`.** It runs before assertions and is not called when
  the request throws, so it cannot be repurposed as reliable cleanup. A body that does not parse no
  longer throws: `After` runs, with the text as a string. With `api.retry` it runs once, for the
  attempt that ended the loop. The interface is documented as legacy and may be removed.

## The shipped example is only partly a template for this

`<root>/example/User.IntegrationTests` is worth reading for DSL mechanics — matchers, `depends`,
`bodyFromFile`, arrays, GraphQL. **Do not copy most of its data strategy.** Its older files use
hardcoded emails (`test@test.com`) and rely on cross-file ordering, which only works because
`make integration` runs `rm -f` on the database before every run. Against a deployed environment,
those files fail on their second run.

The exception is `11-generated-data.yaml`: every user it creates has a generated email, and
`make integration` runs it a second time against the same running services. That file is the
pattern to copy.
