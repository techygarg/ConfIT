# Troubleshooting

Symptom, cause, fix: for failures that happen *around* the tests rather than inside them. For a test that runs and fails its assertions, read [the field-level output](./failure-output.md) instead. Working configurations for every case live in [`example/`](../example).

Search this page for the text you see. Each entry has one cause; if yours doesn't fit, the last section shows how to look.

---

## Discovery and startup

### The run reports zero tests

`TestReader` reads from the **build output directory**, not the source tree. A test file that is not copied there does not exist at runtime. List the `TestCase` folder under the project's build output to see what shipped.

The ConfIT **NuGet package copies `suite.config.yaml` and everything under `TestCase/`** (`.yaml`, `.yml`, `.json`, `.graphql`, any depth) by itself, so a project that installed the package needs no entry per file. If the folder is empty or missing, check in order:

1. The project references ConfIT with a `PackageReference`. A `ProjectReference` does not receive the package's targets, so add `<Import Project="…\src\ConfIT\build\ConfIT.targets" />`.
2. `ConfITCopyTestFiles` is not `false`, and `ConfITTestFolders` (default `TestCase`) names the folder the files are in. Suite hooks live in their own folder: set `<ConfITTestFolders>TestCase;Hooks</ConfITTestFolders>`.
3. The SDK's default items are on (`EnableDefaultItems` and `EnableDefaultNoneItems` are not `false`).
4. The file has one of the four extensions: `notes.md` and `appsettings.Tests.json` are not copied.

If the files arrive but **flat** in the output folder (no `TestCase/` subfolder), the project directory is reached through a symbolic link: MSBuild drops the folder part of globbed items there. Build from the real path (`cd -P`).

Anything the targets do not cover needs an explicit entry, which always keeps working:

```xml
<None Update="appsettings.Tests.json">
  <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
```

See [Test files are copied automatically](./suite-setup.md#test-files-are-copied-automatically).

### `Suite config file not found`

The same cause, for the config file. It is read by file name relative to the working directory, which is the output directory during a test run.

### Every test is skipped

A tag filter is active and the tests carry no `tags:`. With `strategy: tags`, an untagged test is skipped whenever the filter's environment variable is set. Tag the tests, or unset the variable. Check that no fixture calls `Environment.SetEnvironmentVariable` for the filter variable: a hardcoded filter hides tests from CI while the suite still reports green.

See [Test Filtering](./test-filtering.md).

### The app never becomes ready (command mode)

`AppLauncher` throws with the elapsed timeout, the command it ran, and the readiness target it was polling. Read those three values first, then work down:

1. The command fails immediately: run it by hand **from the test output directory**, since relative paths in `startup.command` resolve from there.
2. The app listens on a different port or path than the probe checks.
3. The first run includes a build. Raise `timeoutSeconds`, or pre-build and pass a no-build flag.
4. The app is waiting on a dependency that is not up yet.

The probe checks on each interval whether the process already exited, and reports the exit code and captured output when it has. Read that before raising the timeout. See [Readiness Probes](./app-launcher.md#readiness-probes).

### `Address already in use`, or a port that is busy

A previous run's process survived: the service on 5170, the mock server on 8888, a token stub on 8887. Add a `stopCommand` that kills by port ([Stopping the Process](./app-launcher.md#stopping-the-process)), or free the port by hand: `lsof -nP -iTCP:8888 -sTCP:LISTEN` shows the owner. In the example project `make services-stop` does it. `AppLauncher` verifies its port is free before starting, so this surfaces at startup rather than mid-run, as `Port 5170 is already in use. Free it before starting the app.`

`mock.url … is in use` is a different cause: usually two test classes share the `mock.url` and run in parallel. Put them in one xUnit collection, and call `base.Dispose()` in any `Dispose` override ([Several test classes in one run](./suite-setup.md#several-test-classes-in-one-run)).

### The suite summary never prints

The fixture is not disposing `BootstrappedSuite`. `Dispose()` runs the teardown hook, prints the summary and then shuts the infrastructure down; a fixture that swallows it loses all three. Or the logger hides it: `dotnet test` shows a test project's console output only from `--logger "console;verbosity=normal"` up, so run `dotnet test --logger "console;verbosity=detailed"`.

---

## Mocks

### Outbound calls reach the real dependency

The application, not ConfIT, decides where its dependencies point. Its test configuration must aim the dependency's base URL at the `mock.url` from `suite.config.yaml`. In in-process mode that is the settings file named by `startup.settings`; in command mode the launched app reads its own configuration, usually selected by an environment variable the command sets (or passed with [`env:`](./app-launcher.md#step-3--add-suiteconfigyaml-to-your-test-project)).

### A test fails with an unexpected status and the mock looks correct

WireMock answers `404` to any outbound request that matches no stub, and the service then fails in its own way. Two ways to see what actually arrived:

- Add `mock.strict: true` to the test. A call no stub matched fails the test and names the request and the closest stub: `Unmatched outbound request: GET /api/other?x=1 — closest stub: GET /api/demo` ([Mock checks](./failure-output.md#mock-checks-verify-and-strict)).
- Set `enableLogs: true` under `mock:` to log every request WireMock receives.

Then compare with the interaction: the method, the path, **every** declared query parameter and header must match exactly; the body matches structurally. An interaction that over-specifies (a header the client never sends) never matches.

### A test passes although every mock is missing

The unmatched `404`s made the service take its dependency-failure path, which may be exactly the error the test expected. Add `mock.strict: true` and a `verify:` count to the stubs, so a missing or unused one fails the test.

### Mock interactions are ignored entirely

`mock.url` is missing from `suite.config.yaml`, so no mock server was created and the stubs are ignored. In an integration suite this is by design: remove the `mock:` blocks from the test definitions. A test with `verify` or `mock.strict` is not ignored: it fails, saying the suite has no mock server.

### `Mock call count for …` says `got 0` although the service called the stub

- The call did not match the stub: compare method, path, query and headers (above). A call that matched no stub is never counted for one.
- `verify` carries a `body` or `headers` the call did not carry: only calls that match **and** carry them are counted.
- The call was delayed, and the service gave up before it was answered: the server records a call once it has answered, so a stub the service stopped waiting for can't be verified. Verify the other stubs instead.

### `has both 'response' and 'responses'`, or another message naming `mock.interactions[n]`

A stub definition is inconsistent. The message names the interaction by its position and the request it matches; the full list of definition errors is in [Mistakes in the definition](./failure-output.md#mistakes-in-the-definition).

---

## Setup, cleanup and retries

### The suite does not start: `hooks.setup step '…' failed`

A step of the setup hook failed, so the suite stopped before the first test and stopped whatever it had started. The message names the file and the step, followed by the step's own failure. Fix the step the way you would fix a test; if it needs data, check the environment is reachable and that the service is up.

### A hook file is not found

`'hooks.setup' names 'Hooks/setup.yaml', which does not exist (looked in …)`: the path is relative to the test output folder, and the `Hooks` folder is probably not copied. Add `<ConfITTestFolders>TestCase;Hooks</ConfITTestFolders>` ([Suite hooks](./suite-setup.md#suite-hooks)).

### A teardown step was skipped

That is the design when its cleanup has nothing to do. A step is skipped, not failed, when a variable it uses was never extracted (the creating test failed first), when its own `depends:` did not pass, or, with the reason `no test of this file ran`, when every test of its file was skipped. See [`teardown`](./test-file-format.md#teardown).

### Setup runs more than once

Hooks run once per **fixture instance**, and each test class that uses `IClassFixture<TestSuiteFixture>` gets its own. Generated values (`{{$randomEmail}}`) keep the second run from clashing inside the service, but a step with `vars` or `extract` fails the second fixture's startup with a variable collision naming the step, because variable names are process-wide. Share one fixture between the classes ([Make a suite safe to run twice](./rerunnable-suites.md#step-3-put-in-place-what-the-whole-suite-needs)).

### `api.request.timeoutMs … is larger than the HttpClient's own timeout`

A per-attempt limit above the client's timeout (100 seconds unless you changed `HttpClient.Timeout`) could never take effect, so it is rejected before the request. Lower it, or raise `HttpClient.Timeout` on the client you pass to `TestHttpClient` (manual wiring; the bootstrapper uses the default).

### `Failed after N attempts`

The test used `api.retry` and never passed. The failures that follow are the **last** attempt's. Check by hand that the service reaches the expected state at all, then raise `attempts` or `intervalMs` ([Test work that settles later](./testing-asynchronous-work.md)).

---

## Auth

### The `Authorization` header is missing

The `auth:` block must sit inside the section actually in use: `component:`, or the **active** integration environment. An `auth:` block under an inactive environment does nothing.

### OAuth2 fails at startup

The token request happens once, eagerly, when the provider is constructed. When the token endpoint is itself a stub started by the fixture, that server must be running **before** `SuiteBootstrapper` is called. See [Auth Profiles](./auth-profiles.md).

### `Unresolved env var`

Export it before the run. The failure is deliberate: a missing secret fails loudly at load rather than producing 401s test by test.

---

## State and ordering

### Tests pass alone and fail in a full run

Shared state. Files load alphabetically and share one variable store, so a test that depends on data created earlier is coupled to that ordering. In order of preference: make the test self-sufficient (create what it needs in its own file, chained with `extract`, `{{inject}}` and `depends`), or move it into the file that creates the state, after its prerequisite. `depends:` cannot cross files.

### `UndefinedVariableException` for a variable that clearly exists

The producing test did not pass (`extract` runs only on success), or it runs later in the alphabetical file order. Add `depends:` on the producer so the dependent skips with a readable reason instead of failing on the missing variable. See [Test Dependency Graph](./test-dependency-graph.md).

### `AmbiguousVariableException`

Two tests extracted the same short name. Reference it with the full prefix, `{{TestName.varName}}`, or rename one of them.

---

## Environments, building and secrets

### The wrong environment is used

Resolution order: the `environment:` argument to `ForIntegration`, then `TEST_ENVIRONMENT`, then the `default:` key in the YAML. An argument hardcoded in the fixture wins over the environment variable and makes CI unable to switch: prefer leaving it unset.

### The suite builds locally but not in CI

Check the target framework against the `TargetFrameworks` of the ConfIT package. Confirm every file the suite reads is committed **and** registered: a locally present file that was never added to git produces "no tests discovered" only on the CI machine.

### A failing test shows the request, and a secret is visible

A failing test prints the request it sent, with `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie` and the `auth` block's header masked as `***`, and a failed header check never quotes their values. Any other secret header: list it under `redactHeaders` ([`redactHeaders`](./suite-setup.md#redactheaders)). Bodies and URLs are printed as sent, so keep secrets in headers.

---

## Where to look first

```bash
bash tools/verify-suite.sh <path to test project>
python3 tools/check-testcases.py <path to test project>
```

The first reports package references, config presence and registration, fixture and test-class shape, hardcoded filters and framework mismatch. The second validates the test definitions: `depends`, variables, files, mocks, the pacing settings, HTTP methods and regular expressions, before any of them turn into a confusing test failure; it also warns about a key ConfIT does not read (a misspelled `matcher.ignores` is ignored without a word) and names the nearest one. Then read [the failure output](./failure-output.md).
