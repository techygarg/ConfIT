# ConfIT

ConfIT is a .NET library for declarative API integration testing. Tests are defined in JSON or YAML files. ConfIT handles the rest.

---

## Install

```bash
dotnet add package ConfIT
```

ConfIT targets .NET 9 and .NET 10, and its test classes are built on xUnit v2 (`[Theory]` / `[MemberData]`). Start with [Suite setup](https://github.com/techygarg/ConfIT/blob/main/doc/suite-setup.md). The package copies `TestCase/**` and `suite.config.yaml` to the build output by itself. Upgrading from 3.x? Read [Upgrading](https://github.com/techygarg/ConfIT/blob/main/doc/upgrading.md): ConfIT no longer brings in FluentAssertions.

---

## Philosophy

Most API test suites consist of the same four things repeated: build a request, send it, assert the response, clean up. Writing that in C# for every test produces hundreds of lines of code that say the same thing differently. It is hard to scan, hard to contribute to, and easy to get wrong.

ConfIT is built on a different premise: **a test should be data, not code**. You describe what to send and what to expect. ConfIT executes it. The majority of real-world scenarios — happy paths, error cases, mock interactions, dynamic fields, data flowing between tests — are expressible without writing any C#.

The result is test files that anyone on the team can read, review, and add to — engineers, QA, and non-engineers alike.

---

## What It Does

**One format, two test levels.** The same JSON or YAML format describes a component test (the service runs in-process or as a started process, its dependencies mocked via WireMock) and an integration test (real services, real network). An integration test leaves out the `mock:` block; everything else is written the same way, and the suite's configuration chooses the mode.

**Rich assertions, no assertion code.** The `matcher` block handles dynamic fields declaratively:
- `ignore` — exclude fields from comparison (IDs, timestamps)
- `pattern` — validate a field with a regex, then exclude it from the diff
- `semantic` — type-aware named assertions: `isUuid`, `isIsoDate`, `isEmail`, `greaterThan(n)`, `oneOf(a,b)`, `isUrl`, and more
- `assert` — expressions over the response: `startsWith`, `gt`, `count`, `exists`, …
- `mode: subset` and `arrayOrder: any` — relax a comparison; response headers, text and XML bodies are asserted too

One failure reports **everything** wrong with a response, and a failing test prints the request and a `curl` line, with secrets masked.

**Declarative data flow.** `extract` captures values from responses. `{{varName}}` injects them into later tests, and `{{$uuid}}`, `{{$randomEmail}}` and per-test `vars` keep data unique so a suite can run twice. The create-then-retrieve pattern needs no C#.

**Tests that wait, clean up and break things on purpose.** `api.retry` polls for work that settles later, with per-request timeouts and delays. A file's `teardown:` and suite setup/teardown hooks keep an environment clean. Mock stubs can `verify` how often the service called them, answer differently on each call, fail the test on a call no stub matched, run slow, or drop the connection.

**GraphQL support.** A `graphql` block (`query`/`queryFromFile`/`variables`/`operationName`) composes the request envelope for you — the same matchers, `extract`, and mocking apply to GraphQL endpoints as to REST.

**Declarative auth.** Bearer, OAuth2 client credentials, and API key auth are configured in `suite.config.yaml`. No custom C# provider for the common cases.

**Language-agnostic testing.** The `AppLauncher` mode starts any process from a shell command and speaks HTTP. Test a Go API, a Node.js service, or a Python microservice with the same test files. The service manages its own test environment; ConfIT just invokes the command.

**Test files copied for you.** The package copies `suite.config.yaml` and everything under `TestCase/` to the output folder, so a new test file needs no project edit.

**Minimal fixture setup.** `SuiteBootstrapper.ForComponent`, `ForCommand`, and `ForIntegration` wire the entire suite from a single `suite.config.yaml` call. A typical fixture is five lines.

---

## Quick Look

```yaml
# TestCase/user.yaml
CreateUser:
  tags: [smoke, user]
  api:
    request:
      method: POST
      path: /api/users
      body:
        name: Alice
        email: alice@example.com
    response:
      statusCode: 201
      body: {}
      extract:
        userId: $.body.id
      matcher:
        semantic:
          id: isUuid

GetUser:
  depends: [CreateUser]
  api:
    request:
      method: GET
      path: /api/users/{{userId}}
    response:
      statusCode: 200
      body:
        name: Alice
        email: alice@example.com
      matcher:
        ignore: [createdAt]
```

```csharp
// One-line fixture setup
_suite = SuiteBootstrapper.ForComponent<Startup>("suite.config.yaml");

// One-line test execution
await Execute(testName, test, sourceFile);
```

---

## Agent Skills

Three agent skills live in the repository — one for wiring up a suite, one for writing component tests from your controller and its mocks, and one for writing black-box API tests from an OpenAPI spec or collection. They install as an agent plugin (Claude Code, Codex, more over time) and are not part of this package.

→ [Agent Skills documentation](https://github.com/techygarg/ConfIT/blob/main/doc/ai-skills.md)

---

## Full Documentation

→ [github.com/techygarg/ConfIT](https://github.com/techygarg/ConfIT)

→ [Upgrading](https://github.com/techygarg/ConfIT/blob/main/doc/upgrading.md) — what changed for existing suites, and what to do
