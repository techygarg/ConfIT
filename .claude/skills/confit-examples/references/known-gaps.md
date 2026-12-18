# Known gaps

Capabilities that have no example on purpose, each with its reason. `make examples.check` sees only the names in
`src/`; this file holds what it cannot see, so a gap that is known is not rediscovered as new, and one that can now be
built is noticed. Read it in every audit. When an example is built, remove its row; when a new gap is found that cannot
be built yet, add one with the reason.

## Not yet demonstrated

A passing example could show these, but something outside the example suites is missing first.

| Capability | Belongs in | Why there is no example yet |
|---|---|---|
| `verify: { headers }` counts only the calls that carry those headers | component, AppLauncher | The sample service sends no custom header to its dependency, so there is nothing to match. Give `JustAnotherServiceProvider` a fixed request header (for example `X-Caller`), then add the example. |
| A stub answers only a request that carries the listed `request.headers` | component, AppLauncher | Same reason as `verify.headers`: the service sends no header a stub could require. |
| `auth: type: bearer` sends a fixed token as `Authorization: Bearer` | integration | Only the `qa` environment declares it, and `make integration` runs `local`. |
| `auth: type: api-key` sends a key in a named header | integration | No suite configures it. |
| `auth.scope` is sent in the OAuth2 token request | AppLauncher | The token stub (`TestSuiteFixture.cs`) ignores the request, so a scope line would pass unchecked. |
| A command-mode service can be probed over HTTP (`readiness.url`) instead of TCP | AppLauncher | The AppLauncher suite probes a TCP port; no suite uses the HTTP probe. |

## Never demonstrated by an example

A passing example cannot show these. The unit-test pipeline harness proves them instead.

| Capability | Why |
|---|---|
| A test whose `depends` prerequisite failed or was skipped is skipped, with the reason, and never fails for it | A failure path cannot be a passing example. |
| Every problem is reported at once, with the request and a `curl` line | A failure cannot be a passing example; the unit tests pin each message. |
| The tag or name filter chosen by an environment variable limits which tests run | A run-level behaviour; the second pass of `make integration` filters to the `rerunnable` tag. |
| `enableLogs` | A logging switch: a passing example cannot assert console output. This one is waived in `example-coverage.py` (`EXCEPTIONS`). |
