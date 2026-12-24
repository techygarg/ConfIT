# Environments and Auth

The two things a black-box suite must settle before any test is written. Depth:
`<root>/doc/auth-profiles.md` and `<root>/doc/suite-setup.md`.

---

## Environments

Named blocks under `integration:`, each carrying its own `api`, `auth`, `folders` and `filter`:

```yaml
integration:
  default: local
  local:
    api: { url: http://localhost:5000 }   # your service's port
    filter: { strategy: tags, envVariable: TEST_TAGS }
  qa:
    api:  { url: "${QA_API_URL}" }
    auth: { type: bearer, token: "${QA_API_TOKEN}" }
    filter: { strategy: tags, envVariable: TEST_TAGS }
```

**Selection order**, highest first:

1. the `environment` argument to `SuiteBootstrapper.ForIntegration(configFile, environment)`
2. the `TEST_ENVIRONMENT` process variable
3. the `default:` key
4. none of the above → the suite fails to load

```bash
TEST_ENVIRONMENT=qa TEST_TAGS=smoke dotnet test
```

An unknown name fails loudly (`No environment 'staging' found in the integration section`), and a
hardcoded `environment:` argument in the fixture beats `TEST_ENVIRONMENT`, which makes CI unable
to switch — prefer leaving it unset.

Only the **active** environment's block is parsed. A `${VAR}` in an inactive block is never
resolved, so unused environments cannot break a run.

## Auth profiles

| `type` | Required | Optional |
|---|---|---|
| `bearer` | `token` | `headerKey` (default `Authorization`) |
| `oauth2-client-credentials` | `tokenUrl`, `clientId`, `clientSecret` | `scope`, `headerKey` |
| `api-key` | `headerKey`, `value` | — |

ConfIT adds the `Bearer ` prefix for bearer and OAuth2; do not include it in the value.

### Two constraints that shape what you can test

**Auth is suite-level.** The provider is asked for a token before every request.

**A test that sets the auth header itself replaces it.** Put the header the provider uses (usually
`Authorization`) in the test's `api.request.headers` and that value is sent alone, so a wrong or
expired token on one test is how you assert the `401`:

```yaml
GetProfile_WithAnExpiredToken_IsRejected:
  api:
    request:
      method: GET
      path: /api/profile
      headers: { Authorization: Bearer expired-token }
    response: { statusCode: 401 }
```

A test cannot remove the header, though. To assert what happens with **no** credential at all,
use an environment block with **no `auth:`**, and run those tests against it:

```yaml
integration:
  qa-noauth:
    api: { url: "${QA_API_URL}" }
    filter: { strategy: tags, envVariable: TEST_TAGS }
```

```bash
TEST_ENVIRONMENT=qa-noauth TEST_TAGS=auth dotnet test
```

Now a test in that run genuinely sends no credential, or exactly the one it declares.

### OAuth2: fetched once, never refreshed

The token request is a single blocking `POST` in the **provider's constructor** — at suite
startup, before the first test. The `access_token` is cached for the entire run.

- **There is no refresh and no expiry handling.** A suite that runs longer than the token's TTL
  starts returning 401s partway through, and ConfIT will not recover. For a long QA suite, either
  keep the run short, or supply a custom `IAuthTokenProvider` that refreshes.
- **A token failure fails the whole suite, not one test.** An unreachable endpoint, a non-2xx
  response (the message names the URL, the status and the endpoint's own error), a `200` that is
  not JSON, or a missing `access_token` field throws before any test runs. An unreachable endpoint
  surfaces as .NET's own `HttpRequestException`.

### Anything else

A time-based or rotating value: implement `IAuthTokenProvider` (`HeaderKey()` + `Token()`) and
wire it through the adapter-chain setup (`TestHttpClient.Create(url, provider)`). `Token()` is
called per request, so it can vary, but it takes no argument and never sees the request or the test.
A signature over the request belongs in an `ITestProcessor.Before`; other credentials for one test
go in that test's `api.request.headers`. See `<root>/doc/auth-profiles.md`.

## Auth tests worth writing

Given the constraint above, split them by run:

| Test | Where |
|---|---|
| happy path carries a valid credential | the normal authenticated run — implicit in every test |
| no credential → `401` | an environment block with no `auth:` |
| malformed or expired credential → `401` | same, with the bad token declared on the test |
| valid credential, insufficient scope or role → `403` | an environment block whose `auth:` uses the lesser-privileged credential |
| wrong tenant or another user's resource → `403`/`404` | the normal run, requesting a resource the credential should not reach |

The last one is the highest-value and most often missed: it needs no special environment, only a
resource identifier the token should not be able to see.

## Secrets

Every credential comes from `${ENV_VAR}` — never a literal in a committed file.

Two interpolation mechanisms exist, and they behave differently:

| | In `suite.config.yaml` | In test definitions |
|---|---|---|
| Applies to | a string in the active section, except inside a list (`redactHeaders`) and in `integration.default` | `path`, `params`, `headers`, `body`, expected bodies |
| Name pattern | capitals, digits and underscores; `${my_var}` is left as written, without an error | permissive |
| Fails | at suite load, naming the field | when that test runs |

Both fail loudly; neither substitutes an empty string. `${ENV}` and `{{extracted}}` are separate
namespaces — the first is the process environment at load, the second is data captured from an
earlier response.
