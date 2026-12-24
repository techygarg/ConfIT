# ConfIT

[![Build, Test & Checks](https://github.com/techygarg/ConfIT/actions/workflows/build.yml/badge.svg)](https://github.com/techygarg/ConfIT/actions/workflows/build.yml)
[![NuGet version (ConfIT)](https://img.shields.io/nuget/v/ConfIT?color=green&logo=nuget&logoColor=green)](https://www.nuget.org/packages/ConfIT/)

ConfIT is a .NET library for declarative API integration testing. Define tests in YAML or JSON — no boilerplate for the common case. ConfIT sends the request, sets up and verifies the mocks, matches the response and asserts on it, passes values between tests, and retries work that settles later; you write the test definitions.

It works at two levels: **component tests** (service runs in-process, external dependencies mocked via WireMock) and **integration tests** (full environment, real services). Both levels use the same DSL and the same xUnit setup pattern.

📖 [ConfIT — A Declarative Way to Define Your Integration Tests](https://www.linkedin.com/pulse/confit-declarative-way-define-your-integration-tests-rahul-garg/) — background and motivation from the author.

---

## Why ConfIT

![Test process flow](./doc/image/test-process-flow.jpeg)

Component and integration tests share a large common surface — how tests are defined, how requests are built, how responses are matched. ConfIT abstracts that surface so you write it once.

- **Readable test definitions.** A JSON or YAML file is easier to scan than C# test code, and easier for QA and non-engineers to contribute to.
- **No repeated boilerplate.** Adding a test is editing a file — not creating a new class, wiring up a factory, and writing assertions by hand.
- **One format across both test levels.** The same format works in a component suite (with mocks) and an integration suite; an integration test leaves out the `mock:` block, and only the fixture configuration differs.
- **Rich assertion model.** `ignore`, `pattern` regex, and `semantic` type-aware matchers handle dynamic fields declaratively; `assert` expressions (`startsWith`, `gt`, `count`, …) state facts a value can't, `mode: subset` and `arrayOrder: any` relax a comparison, and response headers, text and XML bodies are asserted too. One failure reports **everything** wrong with a response, and a failing test prints the request and a `curl` line.
- **Declarative data flow.** `extract` captures values from responses; `{{inject}}` passes them forward — no C# required for the typical create-then-retrieve pattern. Generators (`{{$uuid}}`, `{{$randomEmail}}`, …) and per-test `vars` keep the data unique, so a suite can run twice against the same environment.
- **Tests that wait, clean up and break things on purpose.** `api.retry` polls for work that settles later, with per-request timeouts and delays; a file's `teardown:` and suite setup/teardown hooks keep an environment clean; mock stubs can `verify` how often the service called them, answer differently on each call, fail the test on a call no stub matched, run slow, or drop the connection.
- **Language-agnostic.** With [AppLauncher](doc/app-launcher.md), ConfIT runs any shell command and speaks HTTP — test a Go API, a Node.js service, or a Python microservice using the same test files. Your API manages its own test environment; ConfIT just invokes the command.

---

## Getting Started

→ **[Suite Setup](doc/suite-setup.md)** — install the package, write a `suite.config.yaml`, and call `SuiteBootstrapper.ForComponent` / `ForIntegration` / `ForCommand` — that's the fixture. Start here.

→ **[Test Execution Flow](doc/test-execution-flow.md)** — ASCII flow diagrams showing what happens at runtime across all three suite types.

→ **[AI Agent Skills](doc/ai-skills.md)** — three skills that let a coding agent set up a suite, write component tests from your controller, and write API tests from your spec. Install as a plugin:

```
/plugin marketplace add techygarg/ConfIT
/plugin install confit@confit
```

Codex has its own manifest; more agents are added over time. The skills read the live [`example/`](example) suites rather than carrying templates, so what they show you is what CI proves works.

---

## Documentation

### Writing Tests

| Document | What it covers |
|---|---|
| [Test File Format](doc/test-file-format.md) | Full DSL reference — every field in JSON and YAML, `bodyFromFile`, `override`, query `params`, response headers, text and XML and empty responses, `teardown:`, `retry`, delays and timeouts, multi-file rules |
| [Mock Interactions](doc/mock-interactions.md) | Declaring WireMock stubs inline for component tests — request matching, response definition, `responses` sequences, `verify` call counts, `strict` mode, slow and dropped-connection stubs, text and XML stubs, YAML anchor reuse |
| [GraphQL Support](doc/graphql-support.md) | `graphql` request block — composing query/mutation envelopes, `queryFromFile`, mutations with `extract`, matching GraphQL error arrays |
| [Test Filtering](doc/test-filtering.md) | Running a subset by tag (`TEST_TAGS`) or name (`TEST_NAMES`), CI patterns, and how cleanup steps and suite hooks behave under a filter |

### Assertions and Data Flow

| Document | What it covers |
|---|---|
| [Matchers and Patterns](doc/matchers-and-patterns.md) | `ignore`, `pattern` regex, `semantic` named matchers (`isUuid`, `greaterThan`, `isEmail`, …), `assert` expressions and operators, relaxed matching (`mode`, `arrayOrder`), header matchers, array-wildcard (`*`) segments, custom matchers |
| [Variable Extraction + Injection](doc/variable-extraction-and-injection.md) | `extract` from responses, `{{varName}}` injection into later tests, `{{$generator}}` values, per-test `vars`, `${ENV}` for environment values |
| [Test Dependency Graph](doc/test-dependency-graph.md) | `depends:` field — skip dependents when a prerequisite fails, cascading skip propagation, load-time validation, cleanup steps and retried tests |

### Suite Startup Modes

| Document | What it covers |
|---|---|
| [AppLauncher](doc/app-launcher.md) | Out-of-process startup — run any language/framework, app manages its own test environment, language-agnostic testing |

### Auth

| Document | What it covers |
|---|---|
| [Auth Profiles](doc/auth-profiles.md) | Bearer, OAuth2 client credentials, API key — declarative YAML config; custom `IAuthTokenProvider` for signing and complex flows; OAuth2 WireMock testing pattern; YAML-based header verification |

### Guides

| Document | What it covers |
|---|---|
| [Make a suite safe to run twice](doc/rerunnable-suites.md) | Generated data, `teardown:`, suite setup and teardown hooks, and the second pass that proves it |
| [Test work that settles later](doc/testing-asynchronous-work.md) | Polling with `retry`, choosing `attempts` and `intervalMs`, per-attempt timeouts, delays |
| [Simulate a failing dependency](doc/simulating-dependency-failures.md) | Slow, dropped, recovering and wrongly formatted dependencies in component tests, with `verify` to prove the service's reaction |

### Operations and Extension

| Document | What it covers |
|---|---|
| [Reading Failure Output](doc/failure-output.md) | Per-field failure messages, path notation, the request that failed, several failures in one run, retry exhaustion and timeouts, mock-check and hook failures, definition errors, suite summary table, debugging tips |
| [Extending ConfIT](doc/extending-confit.md) | `ITestOutputLogger`, `ITestProcessor` / `ITestProcessorFactory` hooks, overriding `BaseTest` (`Verify`, `Execute`, `SaveApiResponse`) and `ConfITAssertionException`, custom semantic matchers, `IAuthTokenProvider` |
| [Upgrading](doc/upgrading.md) | Moving to 4.0.0: what changed for existing suites and projects, who is affected, and what to do |
| [Troubleshooting](doc/troubleshooting.md) | Symptom → cause → fix for discovery, startup, mocks, hooks, retries, auth and environments |
| [AI Agent Skills](doc/ai-skills.md) | `confit-suite-setup`, `confit-component-tests`, `confit-integration-tests` — plugin install, why authoring splits by persona, plus two standalone validation scripts |

---

## Example Projects

**The best way to understand ConfIT is to read its examples.** Almost every capability is demonstrated by a test in one of the three example suites (component, AppLauncher and integration), and `make ci` runs all of them. An example therefore does two jobs: it shows how a feature is used, and it proves the library does what it shows. When a page here is unclear, open the matching file in [`example/User.ComponentTests/TestCase/`](example/User.ComponentTests/TestCase) or [`example/User.IntegrationTests/TestCase/`](example/User.IntegrationTests/TestCase).

The `example/` directory contains working reference implementations of all three startup modes — see [`example/README.md`](example/README.md) for the mode-to-project map and what is demo-specific:

| Project | Role |
|---|---|
| [`User.Api`](example/User.Api) | Sample ASP.NET Core service — user creation and retrieval |
| [`JustAnotherService`](example/JustAnotherService) | Sample dependency service — email validation |
| [`User.ComponentTests`](example/User.ComponentTests) | Component test suite — in-process server, WireMock dependencies |
| [`User.ComponentTests.AppLauncher`](example/User.ComponentTests.AppLauncher) | Component test suite — AppLauncher (command) mode; app starts as external process, no project reference |
| [`User.IntegrationTests`](example/User.IntegrationTests) | Integration test suite — real services, SQLite database |

---

## Running the Examples

```bash
make              # build + unit + component tests (default)
make component    # component tests only
make component.applauncher  # component tests with the service started as a real process
make integration  # wipe DB, start services, run integration tests (then the rerunnable ones again), stop
make unit         # library unit tests only
make ci           # full pipeline
make help         # list all targets
```

Filter at runtime without changing code:

```bash
TEST_TAGS=lifecycle dotnet test example/User.ComponentTests    # tag filter (the examples use TEST_TAGS)
# a name filter needs `filter: { strategy: tests, envVariable: TEST_NAMES }` in suite.config.yaml first,
# then: TEST_NAMES=CreateUser,GetUserById dotnet test example/User.ComponentTests
```
