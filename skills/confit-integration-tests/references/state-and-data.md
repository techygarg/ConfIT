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

## Cleanup — a trailing test

There are no teardown hooks. What works instead: tests in a file run in definition order, and a
test with **no `depends:`** runs regardless of whether earlier tests failed. So a final delete is
a legitimate declarative teardown.

```yaml
# ... create / read / update tests above ...

DeleteOrder_Cleanup:
  tags: [orders, cleanup]
  depends: CreateOrder
  api:
    request:
      method: DELETE
      path: "/api/order/{{orderId}}"
    response:
      statusCode: 200
      body: { deleted: true }
```

A delete that answers `204 No Content` needs no `body` — omitting it asserts an empty response. Follow
such a delete with a read that expects the `404`, as `User.IntegrationTests/TestCase/10-delete-user.yaml`
does.

Caveats worth stating to the user rather than hiding:

- It needs `{{orderId}}`, which only exists if the create passed — hence `depends: CreateOrder`.
  Without that dependency, a failed create leaves `{{orderId}}` unresolved and the cleanup test
  fails on variable injection instead of skipping, adding a second failure that obscures the
  first. With it, a failed create means nothing was created, so cleanup skips and nothing leaks.
- If the create passed but an assertion in the middle failed, this still runs. That is the point.
- If the run is killed outright, it does not run. Unique, run-tagged data is what limits the damage.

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

## What ConfIT does not support

Verified against the library. Do not design a suite around any of these.

| Capability | Supported | What to do instead |
|---|---|---|
| cleanup / teardown hooks | **no** | trailing delete test, above |
| retry / polling for eventual consistency | **no** | no honest workaround — say so; do not add sleeps to the DSL, there is nowhere to put them |
| per-request timeout config | **no** | inherits `HttpClient`'s 100-second default |
| read-only guard | **no** | tag-based separation, above |
| latency assertions | **no** | durations appear in the summary but cannot be asserted |
| parallel execution controls | **no** | only "sequential within a file" is guaranteed |

Two traps:

- **`timeoutSeconds` is not a request timeout.** It exists only under `startup.readiness`, for
  AppLauncher process startup — a component-mode concern that does not apply here at all.
- **`ITestProcessor.After` is not a `finally`.** It runs before assertions, and is skipped
  entirely when the request throws or the body fails to parse, so it cannot be repurposed as
  reliable cleanup. The interface is documented as legacy and may be removed.

## The shipped example is only partly a template for this

`<root>/example/User.IntegrationTests` is worth reading for DSL mechanics — matchers, `depends`,
`bodyFromFile`, arrays, GraphQL. **Do not copy most of its data strategy.** Its older files use
hardcoded emails (`test@test.com`) and rely on cross-file ordering, which only works because
`make integration` runs `rm -f` on the database before every run. Against a deployed environment,
those files fail on their second run.

The exception is `11-generated-data.yaml`: every user it creates has a generated email, and
`make integration` runs it a second time against the same running services. That file is the
pattern to copy.
