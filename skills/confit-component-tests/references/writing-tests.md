# Writing Component Test Definitions

Compact reference. For depth, read the `doc/` page named in each section — they are on disk at
`<root>/doc/`.

---

## The rule that catches most people

**The expected body must account for every field in the actual response.** Matchers remove the
fields they claim, then whatever is left is compared structurally. A response field that is
neither listed in `body` nor claimed by a matcher fails as `expected: <absent>`.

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
| `tags` | strings; matched against the filter env var. With `strategy: tags` active, an **untagged test is skipped** |
| `depends` | prerequisite test names — same file, defined earlier. Skips instead of failing when one did not pass |
| `mock.interactions` | component only — see `mock-discovery.md` |
| `api.request` | `method`, `path`, `body`, `bodyFromFile`, `override`, `params`, `headers`, `graphql` |
| `api.request.params` | sent as the URL query string, percent-encoded for you — write values plain, never pre-encoded. A key also in `path`'s own query is sent once, with the `params` value. On a `mock` interaction `params` is matched against the service's outbound call instead — see `mock-discovery.md` |
| `api.response` | `statusCode`, `body`, `bodyFromFile`, `override`, `bodyText` (the raw text, exactly), `headers`, `matcher`, `extract` |
| `matcher` | `ignore` (list), `pattern` (field→regex), `semantic` (field→matcher), `assert` (list of `{ path, <operator>: <operand> }` over `$.body`, `$.bodyText`, `$.headers`, `$.statusCode`), `headers` (`pattern` / `semantic` for header values), `mode` (`strict` / `subset`), `arrayOrder` (`ordered` / `any`) |
| `api.response.headers` | headers to compare with the response: names ignore case, `Content-Type` without parameters compares the media type, `~` asserts the header is absent. `matcher.headers.pattern` / `.semantic` validate a header by shape. Unlisted headers are never checked |
| `extract` | name → `$.body.…` / `$.headers['x-…']` / `$.statusCode`. Runs only when the test passes |
| `{{var}}` | injects an extracted value into path, body, headers, params, mock bodies |
| `${ENV}` | a different namespace — process environment, not extracted data |

Nested paths use `__`: `address__city`. A bare key name in `ignore`/`pattern` matches at **every**
depth; a `__` path is anchored to the root.

## Choosing a matcher

Work down; stop at the first line that applies.

1. **Is the value deterministic?** Put the literal in `body`. In component mode state is fresh
   each run, so this covers far more than people expect — assert the real `name`, `email`, `age`.
2. **Does a built-in `semantic` matcher describe it?** Use it:
   `isUuid`, `isIsoDate`, `isIsoDateTime`, `isEmail`, `isUrl`, `isBoolean`, `isNull`, `isNotNull`,
   `isEmpty`, `isNotEmpty`, `greaterThan(n)`, `lessThan(n)`, `hasLength(n)`, `hasLength(min,max)`,
   `contains(x)`, `startsWith(x)`, `oneOf(a,b)`. For a comparison, a count or a header value use
   `matcher.assert` (`gt`, `in`, `count`, `matches`, ...).
3. **Is the format specific to this system?** `pattern` with an anchored regex.
4. **Does the same domain assertion repeat?** Register a custom matcher in the fixture and give it
   a name. That is C# in the *test* project, which the developer owns.
5. **Nothing to assert at all?** Only then `ignore`.

`ignore` is the weakest option — an ignored field is an untested field. Use it for values that
carry no meaning to the test, not merely for values that change.

`semantic` paths take an array index (`items[0]`) but **not** a wildcard. `ignore` and `pattern` accept a
`*` segment to reach across array elements (`errors__*__path`), but never as the final segment.
Depth: `doc/matchers-and-patterns.md`.

## Chaining tests

`extract` → `{{inject}}` → `depends` go together. `extract` runs only on a passing test, so
without `depends` a dependent test fails on a missing variable and hides the real cause. All three
must be in the same file, prerequisites first — files load alphabetically, and `depends` is
file-scoped.

## Which example shows what

All under `<root>/example/`. These are real, CI-verified files — read one rather than working from
a paraphrase.

| Need | File |
|---|---|
| create → read chain, mock anchors, extract/inject/depends | `User.ComponentTests/TestCase/01-user-lifecycle.yaml` |
| 404s, and a 400 driven by a mock response | `User.ComponentTests/TestCase/02-user-errors.yaml` |
| all three matcher types side by side | `User.ComponentTests/TestCase/03-response-matchers.yaml` |
| cascading skips | `User.ComponentTests/TestCase/04-depends.yaml` |
| GraphQL query, mutation, error arrays, wildcards | `User.ComponentTests/TestCase/05-graphql.yaml` |
| the test's own query string via `params`, merged with a query already in `path` | `User.ComponentTests/TestCase/06-query-params.yaml` |
| a `204` with no `body`, verified by a follow-up read | `User.ComponentTests/TestCase/07-delete-user.yaml` |
| OAuth2 against a stubbed token endpoint | `User.ComponentTests.AppLauncher/TestCase/03-oauth2.yaml` |
| `bodyFromFile` + `override` | `User.IntegrationTests/TestCase/04-body-fixtures.yaml` |
| array responses | `User.IntegrationTests/TestCase/05-array-responses.yaml` |
| deeply nested structures | `User.IntegrationTests/TestCase/06-nested-structures.yaml` |

Read `<root>/example/README.md` first — it lists what in those files is demo-specific and must not
be copied.

---

## Diagnosing a failure

**Work the mock angle first.** In component mode it is the most common cause, and it does not
announce itself — an unmatched stub surfaces as an unexpected status code, not as a mock error.
See `mock-discovery.md` §6.

Then the field-level output (`doc/failure-output.md`):

| Output | Meaning | Fix |
|---|---|---|
| both values shown | field present on both sides, values differ | fix the expectation, or claim the field with a matcher if it is legitimately dynamic |
| `actual: <missing>` | expected field absent from the response | the API does not return it — correct the expected body |
| `expected: <absent>` | response carries a field the test does not account for | add it to `body`, or claim it with the right matcher. Blanket-`ignore` last |

Paths use dots for objects and brackets for arrays: `orders[0].lines[2].sku`.

**Zero tests discovered** is never a ConfIT problem — the file never reached the build output. The
ConfIT package copies `TestCase/**` and `suite.config.yaml` itself; a `ProjectReference` setup must
import `ConfIT.targets`, or list the file with a `<None Update>` / `CopyToOutputDirectory` entry.

**Every test skipped** means a tag filter is active and the tests carry no `tags:`.
