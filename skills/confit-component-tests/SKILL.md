---
name: confit-component-tests
description: This skill should be used when a developer asks to "write component tests", "add ConfIT tests for this controller", "I just implemented X, test it", "test this endpoint against mocks", "mock this dependency", "my component test is calling the real service", "the mock isn't matching", or when adding or editing test definitions in a ConfIT suite whose config has a `component:` section. Works from the developer's own source — the controller, its handlers and the outbound clients behind them — to produce test definitions plus the WireMock interactions they need. For black-box tests against a deployed environment, use confit-integration-tests instead.
---

# ConfIT Component Tests

Written by the developer, from their own code, while the service still runs on their machine or
CI. **Two inputs: the controller, and the mocks behind it.** Nothing else is needed and nothing
else should be read.

Setting up the suite itself is a different job — use `confit-suite-setup`.

## Step 0 — Resolve the reference, then confirm the mode

```bash
bash <this skill>/scripts/reference-path.sh
```

It prints the ConfIT repository root, `<root>`. Everything below is relative to it. If it exits
non-zero, stop: the install is broken. Do not write tests from memory — the DSL and matcher set
move between releases.

Then open the target project's `suite.config.yaml`:

- Top-level key is **`component:`** → continue here.
- Top-level key is **`integration:`** → wrong skill. Integration suites cannot mock; hand over to
  `confit-integration-tests`.
- **No suite at all** → hand over to `confit-suite-setup` first.

Note whether `component.mock.url` is set. Without it no mock server runs, and every outbound call
will hit the real dependency.

Read one or two neighbouring files in `TestCase/` before writing anything — match the project's
own file numbering, tag vocabulary and error-body shape. The house style beats any example.

## Step 1 — The controller is the anchor

Identify the controller or endpoint under test: named by the developer, or located in the repo.
Read it for the contract — routes, methods, request DTOs, response types, status codes. Expand
route tokens; a class-level `[Route("api/[Controller]")]` on `OrderController` means `/api/order`.

Do not derive scope from `git diff` by default. The change may already be pushed and the tests
written on a later branch. Use the diff only when the developer says "test what I just changed".

## Step 2 — Go down the call path, for the mocks

This is the half of the job that no spec could give you. Follow controller → handler → outbound
client, and extract for every outbound call: **method, path, query params, headers, body**.

On the way, note the **branch points** — the conditions under which the handler throws or returns
an error. They are usually driven by what a dependency *returned*, which is what makes error
tests writable at all. In ConfIT's own example, `CreateUserCommandHandler` throws
`BadRequestException("Invalid Email.")` when any of three dependency checks comes back
`isValid: false`; the test for that 400 drives it by changing the **mock response**, not the
request body.

Then confirm the dependency's base-URL config key actually resolves to `mock.url` in the test
settings. If it does not, every component test silently calls the real service and may pass for
the wrong reason — that is a suite-setup defect, so hand it over.

Full procedure, including what to do when there is no source to read:
`references/mock-discovery.md`.

## Step 3 — Propose the matrix, confirm once

For the endpoints on that controller:

- the happy path
- each error branch found in Step 2, driven by the mock or by the request
- each `4xx` the controller itself owns (missing resource, invalid input)
- **dependency failure** — a `5xx` or a timeout from a stubbed dependency. This is the matrix
  entry that only component tests can have; integration cannot force it.

Show the list and get one confirmation before writing files. Do not generate a wall of tests
unasked.

## Step 4 — Write

Field reference, matcher decision order and an index of which example file demonstrates which
feature: `references/writing-tests.md`.

Component-specific instincts:

- **State is usually fresh each run, but ConfIT itself does not guarantee it.** It only starts
  the application; whether the store behind it resets is that application's own behavior — true
  of ConfIT's own example (an in-memory EF Core database, recreated per process) but not
  automatic elsewhere. Confirm the app's DB setup — or ask — before assuming it, especially in
  command mode (`ForCommand`/AppLauncher), where the launched process may point at a real,
  persistent store.
- **When freshness is confirmed, exact-value assertions are safe and preferred.** Assert the
  real `name`, `email`, `age`; reach for `semantic`/`ignore` only for genuinely server-generated
  fields such as an id or a timestamp. Fixed literal test data is fine under the same condition —
  do not copy that habit into an integration suite, and do not assume it here without checking.
  When freshness is not confirmed, use generated data (`{{$randomEmail}}`, `vars`) as integration tests do
  (`confit-integration-tests`' `references/state-and-data.md`).
- Mocks go in the `mock:` block of the same test. Reuse a repeated response body with a YAML
  anchor rather than restating it.
- A dependency that fails and then recovers is `responses:` (a list in call order, the last repeating); that the
  service really called it, and how often, is `verify:` (`count`, or `min`/`max`); a call the test did not declare
  fails the test with `mock.strict: true`. `verify` and `strict` are checked once, after the last attempt; a
  `responses:` list moves on with every call and does not restart between attempts. See
  `User.ComponentTests/TestCase/15-mock-verification.yaml` and `doc/mock-interactions.md`.
- A dependency that is slow, drops the line or answers in the wrong format is `delayMs`, `fault` (`emptyResponse` or
  `malformedChunk`) and `bodyText` + `contentType` on the stub's response, alone or inside `responses:`. Pair a delay
  with the service's own timeout setting. See `User.ComponentTests/TestCase/16-mock-faults.yaml`.

## Step 5 — Verify

```bash
python3 <root>/tools/check-testcases.py <path to test project>
```

Errors are what ConfIT itself would reject: `depends:` naming an unknown or later test,
`{{variables}}` that are never extracted, unknown or malformed matcher names, an impossible mock
response or `verify`, an HTTP method ConfIT cannot send, a stub request with no method or path, and
an invalid regular expression in `matcher.pattern`. Warnings are a key ConfIT does not read (with
the nearest known name) and a `2xx` other than `204` with no expected body, since an omitted `body`
expects an empty response. It reads YAML and folds case the way ConfIT does; the full list is in
`<root>/doc/ai-skills.md`.
After adding a file, `bash <root>/tools/verify-suite.sh <path to test project>` reports any test or
fixture file that will not reach the output directory.

Then run the suite. A new test file under `TestCase/` is copied by the ConfIT package's build targets;
if this project lists its files with `<None Update>` entries instead (a `ProjectReference` setup, as
`User.ComponentTests` does), add one with `<CopyToOutputDirectory>Always</CopyToOutputDirectory>`, or
the file will not exist at runtime and the theory will simply not see it.

When a test fails, work the mock angle first — it is the most common cause in this mode. See
"Diagnosing" in `references/writing-tests.md`.

## When the service is not .NET

An AppLauncher suite runs the app as an external process, which may be Go, Node, Python or
anything else. The controller-reading step becomes "find the route declaration in whatever
framework this is" — the shape of the job does not change: find the route, find the handler, find
the outbound calls.

When the source is unreadable or absent, skip straight to the traffic-observation loop in
`references/mock-discovery.md`. It watches HTTP rather than code, so it works in any language.

## Additional resources

- **`references/mock-discovery.md`** — trace the call path, branch points, the narrowest-match
  rule, and the observation loop for when there is no source.
- **`references/writing-tests.md`** — DSL field table, matcher decision order, the example index,
  and diagnosing failures.
- **`<root>/example/README.md`** — what in the examples is structural and what is demo-specific.
- **`<root>/doc/`** — `test-file-format.md`, `matchers-and-patterns.md`, `mock-interactions.md`,
  `graphql-support.md` for depth.
