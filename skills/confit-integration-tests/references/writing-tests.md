# Writing Integration Test Definitions

Compact reference. For depth, read the `doc/` page named in each section — they are on disk at
`<root>/doc/`.

---

## The rule that catches most people

**The expected body must account for every field in the actual response.** Matchers remove the
fields they claim, then whatever is left is compared structurally. A response field that is
neither listed in `body` nor claimed by a matcher fails as `expected: <absent>`.

This bites harder in black-box mode than anywhere else: a deployed service often returns fields
the spec never mentioned. When the spec and the response disagree, **the response wins** — correct
the test against reality, and tell the user the spec is out of date.

Two consequences:

- **Omitting `body` asserts an empty response.** A `204` passes with no `body` key. Against a
  response that has a body it fails with `expected an empty body` — use `body: {}` when every
  field is claimed by a matcher.
- **The body kind follows the response `Content-Type`.** JSON (and `+json`, or no type) is compared as JSON;
  `text/*` is a string at `$.body` (a JSON object or array under `text/*`, and anything `text/json`, is JSON); XML (`application/xml`, `text/xml`, `+xml`) is converted to JSON at `$.body`.
  `bodyText` is an exact match on the raw text of any kind, and `$.bodyText` is addressable by `matcher.assert`
  and `extract`. A body that contradicts its label (HTML behind `application/json`, malformed XML) fails with
  `response body is not JSON` / `is not valid XML` and the content type; `body: {…}` against a text response
  says a JSON body was expected and the response was text; a `body` against an empty response fails with
  `response body was empty`. A `204` only proves the status, so follow a delete with a read that
  proves it.

## Field reference

`doc/test-file-format.md` for the full version.

| | |
|---|---|
| `tags` | strings; matched against the filter env var. When the filter variable is set, an **untagged test is skipped**; unset or empty, everything runs. Also how you separate read-only from write tests |
| `depends` | prerequisite test names — same file, defined earlier. Skips instead of failing when one did not pass |
| `mock` | **not for this suite** — an integration suite has no mock server: stubs are ignored, and `verify` or `mock.strict` fails the test (`tools/check-testcases.py` warns about a `mock:` block and reports `verify` or `mock.strict` as an error) |
| `api.request` | `method`, `path`, `body`, `bodyFromFile`, `override`, `params`, `headers`, `graphql` |
| `api.request.params` | sent as the URL query string, percent-encoded for you — write values plain, never pre-encoded. A key also in `path`'s own query is sent once, with the `params` value |
| `api.response` | `statusCode`, `body`, `bodyFromFile`, `override`, `bodyText` (the raw text, exactly), `headers`, `matcher`, `extract` |
| `matcher` | `ignore` (list), `pattern` (field→regex), `semantic` (field→matcher), `assert` (list of `{ path, <operator>: <operand> }` over `$.body`, `$.bodyText`, `$.headers`, `$.statusCode`), `headers` (`pattern` / `semantic` for header values), `mode` (`strict` / `subset`), `arrayOrder` (`ordered` / `any`) |
| `api.response.headers` | headers to compare with the response: names ignore case, `Content-Type` without parameters compares the media type, `~` asserts the header is absent. `matcher.headers.pattern` / `.semantic` validate a header by shape. Unlisted headers are never checked |
| `extract` | name → `$.body.…` / `$.headers['x-…']` / `$.statusCode`. Runs only when the test passes |
| `{{var}}` | injects an extracted value or a `vars` value into the request (path, params, headers, body), the expected response (body, `bodyText`, headers) and matcher values; the field paths of `semantic` and `pattern` and header names stay as written |
| `vars` | test-level named values, declared once and evaluated in order: `vars: { email: "{{$randomEmail}}" }`. Another test reads one as `{{Test.email}}` |
| `{{$uuid}}` … | generators — `$uuid`, `$now`, `$now(+1d)`, `$timestamp`, `$randomInt(a,b)`, `$randomString(n)`, `$randomEmail`, `$runId`. Fresh on every occurrence except `$runId` |
| `api.retry`, `delayBeforeMs`, `delayAfterMs`, `request.timeoutMs` | re-send until the verification passes (`api.retry: { attempts, intervalMs }`), pause once before the first attempt / once after the test, and give up on one attempt |
| `teardown` | a top-level key of the file (not of a test): cleanup steps written like tests, run after the file's tests even when they failed |
| `${ENV}` | process environment — secrets and values that must come from outside the suite |

Nested paths use `__`: `address__city`. A bare key name in `ignore`/`pattern` matches at **every**
depth; a `__` path is anchored to the root.

`bodyFromFile` + `override` is worth reaching for here more than in component mode: response
bodies from a real service are large, and one fixture with per-test overrides beats repeating it.

## Choosing a matcher

The instinct is the opposite of a component suite's. **You do not control the data**, so assert
what the contract guarantees rather than what the environment holds today.

1. **Did this suite create the value, this run?** Then it is deterministic and you may assert the
   literal — that is what generated data (`{{$randomEmail}}`, `{{$runId}}`) buys you.
2. **Otherwise, does a built-in `semantic` matcher describe it?** This is the default here:
   `isUuid`, `isIsoDate`, `isIsoDateTime`, `isEmail`, `isUrl`, `isBoolean`, `isNull`, `isNotNull`,
   `isEmpty`, `isNotEmpty`, `greaterThan(n)`, `lessThan(n)`, `hasLength(n)`, `hasLength(min,max)`,
   `contains(x)`, `startsWith(x)`, `oneOf(a,b)`. For a comparison, a count or a header value use
   `matcher.assert` (`gt`, `in`, `count`, `matches`, ...).
3. **A system-specific format?** `pattern` with an anchored regex.
4. **A repeated domain assertion?** Register a custom matcher in the fixture. That is C# in the
   *test* project — which you own even with no access to the service's source.
5. **Nothing to assert?** Only then `ignore`.

Avoid exact counts on collections you did not create — `hasLength(3)` is a promise about someone
else's data. Use `isNotEmpty`, or assert the shape of one item you created this run.

`semantic` paths take an array index (`items[0]`) but **not** a wildcard. `ignore` and `pattern` accept a
`*` segment to reach across array elements (`errors__*__path`), but never as the final segment.
Depth: `doc/matchers-and-patterns.md`.

## Chaining tests

`extract` → `{{inject}}` → `depends` go together. `extract` runs only on a passing test, so
without `depends` a dependent test fails on a missing variable and hides the real cause. All three
must be in the same file, prerequisites first — files load alphabetically, and `depends` is
file-scoped.

In this mode the chain usually starts with a create that owns its own generated data, so
the rest of the file operates on something the run definitely owns.

## Which example shows what

All under `<root>/example/`. Real, CI-verified files — read one rather than working from a
paraphrase. Read `<root>/example/README.md` first for what is demo-specific, and see
`state-and-data.md` for why the data strategy in these files does not transfer to a deployed
environment.

| Need | File |
|---|---|
| create → read chain with `extract` / `{{inject}}` / `depends` | `User.IntegrationTests/TestCase/01-user-lifecycle.yaml` |
| error responses | `User.IntegrationTests/TestCase/02-user-errors.yaml` |
| all three matcher types side by side | `User.IntegrationTests/TestCase/03-response-matchers.yaml` |
| `bodyFromFile` + `override` | `User.IntegrationTests/TestCase/04-body-fixtures.yaml` |
| array responses | `User.IntegrationTests/TestCase/05-array-responses.yaml` |
| deeply nested structures | `User.IntegrationTests/TestCase/06-nested-structures.yaml` |
| cascading skips | `User.IntegrationTests/TestCase/07-depends.yaml` |
| GraphQL query, mutation, error arrays | `User.IntegrationTests/TestCase/08-graphql.yaml` |
| query string via `params`, merged with a query already in `path` | `User.IntegrationTests/TestCase/09-query-params.yaml` |
| a `204` with no `body`, verified by a follow-up read | `User.IntegrationTests/TestCase/10-delete-user.yaml` |
| generated values and `vars` | `User.IntegrationTests/TestCase/11-generated-data.yaml` |
| response headers, compared and matched by shape | `User.IntegrationTests/TestCase/12-response-headers.yaml` |
| `mode: subset` and `arrayOrder: any` | `User.IntegrationTests/TestCase/13-subset-and-array-order.yaml` |
| `matcher.assert` | `User.IntegrationTests/TestCase/14-assertions.yaml` |
| text and XML responses | `User.IntegrationTests/TestCase/15-non-json-bodies.yaml` |
| file-level `teardown` and suite hooks | `User.IntegrationTests/TestCase/16-teardown-and-hooks.yaml` |
| `api.retry`, delays and `timeoutMs` | `User.IntegrationTests/TestCase/17-retry-and-timeout.yaml` |
| the built-in semantic matchers | `User.IntegrationTests/TestCase/18-semantic-matchers.yaml` |
| multi-environment config with per-environment auth | `User.IntegrationTests/suite.config.yaml` |

---

## Diagnosing a failure

**Work the data and environment angle first** — in this mode that is the usual cause, not the
assertions.

| Symptom | Likely cause |
|---|---|
| passes once, fails on the next run | created data is not unique per run — see `state-and-data.md` |
| `409`/`400` on a create that used to work | leftover data from an earlier run |
| everything returns `401` partway through a long run | the OAuth2 token expired; it is fetched once and never refreshed |
| everything returns `401` from the first test | auth block is on an inactive environment, or the secret is unset |
| passes locally, fails in CI | a different `TEST_ENVIRONMENT`, or an unexported `${VAR}` |
| a field the spec documents is missing | the spec is out of date — trust the response |

Then the field-level output (`doc/failure-output.md`):

| Output | Meaning | Fix |
|---|---|---|
| both values shown | values differ | fix the expectation, or claim the field with a matcher if it is environment-dependent |
| `actual: <missing>` | expected field absent from the response | the service does not return it here — correct the expected body |
| `expected: <absent>` | response carries a field the test does not account for | add it, or claim it with a matcher |

Paths use dots for objects and brackets for arrays: `orders[0].lines[2].sku`.

**Zero tests discovered** is never a ConfIT problem — the file never reached the build output. The
ConfIT package copies `TestCase/**` and `suite.config.yaml` itself; a `ProjectReference` setup must
import `ConfIT.targets`, or list the file with a `<None Update>` / `CopyToOutputDirectory` entry.
