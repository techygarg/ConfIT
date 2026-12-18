# Competitive Analysis — ConfIT

| | |
|---|---|
| As of | 2026-11-13 |
| Repo snapshot | `main` at `9280dd1` (ConfIT 3.2.0) |
| Scope | Feature comparison with open-source peers, a ranked gap list, and the three must-have enhancements. Analysis only; no library code was changed. |
| Evidence | Source files and git history in this repo, the roadmap in `.lattice/requirements/`, the skills' reference docs, and each peer's own documentation (see Sources). |

## Bottom line

ConfIT's edge is one DSL that drives both component tests (in-process host plus WireMock stubs) and integration tests. Its gaps are basics most peers already ship, and eight of the fifteen gaps below have no item on the roadmap.

The three must-have enhancements, in order:

1. **A complete, tunable response model.** Assert empty and non-JSON bodies, response headers and subset matches, not only whole-body equality.
2. **Tests that rerun against real environments.** Always-run setup and teardown, generated data, and retry or poll-until.
3. **Deeper mocks for component tests.** Verify outbound calls, inject delays and faults, and reuse stubs across tests.

A standalone CLI is the biggest adoption lever, but it is a distribution decision rather than a capability gap, so it ranks next. Four issues worth fixing regardless are listed under Fix first.

## Where ConfIT sits

ConfIT 3.2.0 (Sep 2026, MIT) has about 10.4K [NuGet](https://www.nuget.org/packages/ConfIT) downloads in total and sits in Thoughtworks' [Technology Radar](https://www.thoughtworks.com/radar/tools/confit) Assess ring (Apr 2026), flagged for "limited community adoption and a small ecosystem". Its real competition is hand-written C# helpers and the language-neutral CLIs that QA teams already use.

| Peer | Shape | What it brings |
| --- | --- | --- |
| [Hurl](https://hurl.dev/docs/manual.html) 8.0 (Apr 2026) | Standalone CLI, plain-text format | RFC 9535 JSONPath; header, cookie, body, xpath, regex and duration asserts; `--retry`, `--parallel`; JUnit, HTML, TAP and JSON reports; `newUuid` and `newDate` |
| [Tavern](https://tavern.readthedocs.io/en/latest/) | pytest plugin and `tavern-ci`, YAML | REST and MQTT; `max_retries` and `delay_before/after`†; JSON matching strict by default but switchable per test, plus `list_any_order`† |
| [Karate](https://github.com/karatelabs/karate) (2.1.4 latest) | Java framework | API, mocks, performance and UI in one; `match each/contains`, `retry until`, Scenario Outline, `call`, parallel runner, multipart, XML, SOAP, WebSocket; MIT |
| [Venom](https://github.com/ovh/venom) | Go CLI, YAML suites | HTTP, gRPC, Kafka, RabbitMQ, SQL, Redis and SSH executors; `retry` and `delay`; random-value helpers; xUnit, JSON, TAP and HTML reports; Apache-2.0 |
| [runn](https://github.com/k1LoW/runn) | Go CLI and library, YAML runbooks | HTTP with optional OpenAPI validation, gRPC, DB, SSH; expression assertions; `loop` with `until`; runs inside Go tests with httptest; MIT |
| [Bruno](https://blog.usebruno.com/bruno-tutorial) | GUI plus CLI collections | Git-friendly YAML collections (default from v3.1.0); `bru run` with `--tags` and `--bail`; MIT† |
| [Step CI](https://github.com/stepci/stepci) | CLI, YAML/JSON workflows | REST, GraphQL, gRPC, tRPC and SOAP; MPL-2.0; maintenance status unclear |
| [spec-api](https://spec-api.pages.dev) | .NET 8 CLI, YAML/JSON | Asserts status, body, headers and response time; Markdown reports; the only other .NET-native runner found |
| [Specmatic](https://docs.specmatic.io/contract_driven_development/contract_testing) | OpenAPI-driven | Contract tests, service virtualization and generative tests† |
| [Schemathesis](https://pypi.org/project/schemathesis) | OpenAPI/GraphQL property-based, CLI and pytest | Generates test cases from the schema; stateful chaining through spec links† |
| [Keploy](https://keploy.io/record-replay-testing) | Record and replay | Records real API traffic and replays it with generated mocks† |
| [Alba](https://jasperfx.github.io/alba/guide/security.html) | .NET, code-first | Per-scenario claims (`WithClaim`) and a JWT stub for authentication |

† From search results only; the page was not opened. Karate's feature list is from its 1.5.x README; its releases page shows 2.x as current.

## What ConfIT does today

Each YAML or JSON test runs through one pipeline (inject variables, start stubs, send the request, diff the response, extract values), and the same file serves as a component test or an integration test.

```mermaid
flowchart LR
    A["Read files<br/>TestReader"] --> B["Resolve fixtures<br/>TestCaseResolver"]
    B --> C["Inject variables<br/>VariableInjector"]
    C --> D["Start stubs<br/>HttpMockServer"]
    D --> E["Send request<br/>TestHttpClient"]
    E --> F["Parse body<br/>JToken.Parse"]
    F --> G["Verify<br/>BaseTest.Verify"]
    G --> H["Extract<br/>VariableExtractor"]
    H --> I["Record<br/>TestResultCollector"]

    x4(["Gap 4: always-run setup and teardown"]) -.-> A
    x13(["Gap 13: standalone runner, editor schema"]) -.-> A
    x15(["Gap 15: parallel execution"]) -.-> A
    x9(["Gaps 9, 11: reusable fragments, data-driven rows"]) -.-> B
    x5(["Gap 5: generated data"]) -.-> C
    x78(["Gaps 7, 8: call checks, faults, sequencing"]) -.-> D
    x6(["Gaps 6, 10, 12: retry, identities, non-JSON requests"]) -.-> E
    x1(["Gap 1: empty and non-JSON bodies"]) -.-> F
    x23(["Gaps 2, 3: headers, subset matching"]) -.-> G
    x14(["Gap 14: reports, diagnostics"]) -.-> I
```

Dotted nodes mark where each gap in the list below would plug in. The response-model gaps (1–3) cluster in the parse and verify stages, so they can be built together.

| Area | What exists today |
| --- | --- |
| Test files | `api` (request, response), `mock.interactions`, `tags`, `depends`; JSON or YAML with anchors and comments; `bodyFromFile` with `override`; a `graphql` block |
| Assertions | Status code and a whole-body diff (JsonDiffPatch) with `ignore`, `pattern` (regex) and `semantic` matchers; `__` nested paths and a `*` array wildcard; field-level failure output |
| Semantic matchers | 11 built-ins (`isUuid`, `isIsoDate`, `isIsoDateTime`, `isEmail`, `isNull`, `isNotNull`, `isEmpty`, `isNotEmpty`, `greaterThan`, `lessThan`, `hasLength`) plus custom C# matchers |
| Data flow | `extract` (JSONPath over body, headers and status), `{{var}}` injection, `${ENV}` values; `depends:` skips dependents when a prerequisite fails |
| Mocks | WireMock.Net stubs registered per test (method, path, query, headers, body) with JSON responses; reset before every test |
| Suites | `suite.config.yaml`; startup in-process (`WebApplicationFactory`), by command (AppLauncher, any language) or against named integration environments; bearer, OAuth2 client-credentials and API-key auth; tag and name filters |
| Tooling | Three agent skills (Claude Code and Codex plugins), `tools/check-testcases.py`, `tools/verify-suite.sh`, `make ci` |

Where it already wins:

- One test file runs as a component or an integration test. None of Hurl, Tavern, Venom or runn lists a stubbing layer in the docs reviewed.
- `depends:` skips dependents instead of failing them, so one root failure shows once rather than as a cascade.
- AppLauncher points the same files at Go, Node or Python services.
- First-party agent skills read CI-verified examples; Thoughtworks cited the AI-friendliness of declarative tests as a strength.

## Gap list

Fifteen gaps: seven rated Must, eight Should. Eight have no roadmap item. Gap numbers are used throughout this file.

| # | Gap | ConfIT today | Peers that have it | Roadmap |
| --- | --- | --- | --- | --- |
| 1 | **Must** · Empty and non-JSON responses (204, 201 with Location, text, XML) | Every body goes through `JToken.Parse`, so a 204 throws before the status is checked. Only the skills' reference docs admit this. | [Hurl](https://hurl.dev/docs/asserting-response.html) (bytes, regex, hashes on any body), [Karate](https://github.com/karatelabs/karate) (XML, SOAP) | No |
| 2 | **Must** · Response header assertions | `response.headers` is parsed and variable-injected but never checked | [Hurl](https://hurl.dev/docs/asserting-response.html), [Tavern](https://tavern.readthedocs.io/en/latest/)†, [spec-api](https://spec-api.pages.dev) | No |
| 3 | **Must** · Relaxed matching and richer assertions | Whole-body equality, so every unlisted field must be `ignore`d; arrays compared by position; 11 fixed semantic matchers (no `contains`, `in`, `startsWith`) | [Hurl](https://hurl.dev/docs/asserting-response.html) (JSONPath and predicates), [Tavern](https://tavern.readthedocs.io/en/latest/)† (`strict` off, `list_any_order`), [Karate](https://github.com/karatelabs/karate) (`match contains`, `each`), [runn](https://github.com/k1LoW/runn) (expressions) | Partly: ASSERT-004 covers schema only |
| 4 | **Must** · Always-run setup and teardown | None; the workaround is a trailing DELETE test, which needs a DELETE that returns a body | [Karate](https://github.com/karatelabs/karate) (before/after hooks), [Tavern](https://tavern.readthedocs.io/en/latest/) (pytest fixtures) | Yes: FLOW-003 |
| 5 | **Must** · Generated data (uuid, now, random) | None; the workaround is a `${RUN_ID}` environment variable | [Hurl](https://hurl.dev/docs/templates.html) (`newUuid`, `newDate`), [Venom](https://github.com/ovh/venom) (random helpers) | No |
| 6 | **Must** · Retry or poll-until, delays, per-request timeout | None ("no honest workaround" in the skills docs); 100-second HttpClient default | [Hurl](https://hurl.dev/docs/manual.html), [Venom](https://github.com/ovh/venom), [Tavern](https://tavern.readthedocs.io/en/latest/flow)†, [runn](https://github.com/k1LoW/runn) (`loop` with `until`), [Karate](https://github.com/karatelabs/karate) (`retry until`) | No |
| 7 | **Must** · Verify outbound calls from component tests | Only the inbound response is asserted; WireMock's request log is a debugging aid | The [WireMock](https://wiremock.org/dotnet/what-is-wiremock-net/)† engine itself records requests | Yes: MOCK-001 |
| 8 | **Should** · Sequenced responses, delays, faults | Static stubs (status, JSON body, headers); the embedded engine supports more | [WireMock.Net](https://wiremock.org/dotnet/faults/)† (delays, faults, scenarios), [Karate](https://github.com/karatelabs/karate) (test doubles) | Yes: MOCK-001, MOCK-002 |
| 9 | **Should** · Reusable fragments and default stubs | YAML anchors work within one file only; the same three-stub block is copy-pasted in six example files; no includes | [Karate](https://github.com/karatelabs/karate) (`call`, `callonce`) | No |
| 10 | **Should** · Named identities per test, token refresh | One suite-wide credential; a per-test `Authorization` header is appended, not replaced; the OAuth2 token is fetched once and never refreshed; a 401 or 403 test needs a separate environment block and run | [Alba](https://jasperfx.github.io/alba/guide/security.html) (`WithClaim` per scenario) | No |
| 11 | **Should** · Data-driven tests | Copy-paste | [Tavern](https://tavern.readthedocs.io/en/latest/flow)† (parametrize), [Karate](https://github.com/karatelabs/karate) (Scenario Outline), [Venom](https://github.com/ovh/venom) (`range`), [runn](https://github.com/k1LoW/runn) (`loop`) | Yes: FLOW-004 |
| 12 | **Should** · Non-JSON requests and HTTP options | Request body is always `application/json`; only GET, POST, PUT, PATCH and DELETE; no TLS, redirect or proxy options | [Karate](https://github.com/karatelabs/karate) (multipart, form, XML, SOAP) | No |
| 13 | **Should** · Standalone runner and editor schema | Needs a csproj, a fixture, a test class and a `<None Update>` per test file; no JSON Schema in the repo | [Hurl](https://hurl.dev/docs/manual.html), [Tavern](https://tavern.readthedocs.io/en/latest/) (`tavern-ci`), [Venom](https://github.com/ovh/venom), [runn](https://github.com/k1LoW/runn), [Bruno](https://blog.usebruno.com/bruno-tutorial)†, [spec-api](https://spec-api.pages.dev) | Yes: TOOL-003, TOOL-004 |
| 14 | **Should** · Machine-readable reports and failure diagnostics | Console summary only; `ITestReporter` is internal and unwired; failures show actual and expected bodies but not the request that was sent | [Hurl](https://hurl.dev/docs/manual.html) (JUnit, HTML, TAP, JSON), [Venom](https://github.com/ovh/venom) | Partly: TOOL-002 covers reports, not diagnostics |
| 15 | **Should** · Parallel execution | Static `VariableStore` and `TestDependencyStore`, fixed mock port, WireMock started per test instance; only "sequential within a file" is guaranteed | [Hurl](https://hurl.dev/docs/manual.html) (`--parallel`), [Karate](https://github.com/karatelabs/karate) (parallel runner) | No; the singletons are a stated design choice |

† From search results only.

## Top three must-haves

Build these three, in this order: a complete response model, rerunnable tests for real environments, then deeper component-test mocks.

### 1. A complete, tunable response model (gaps 1–3)

Make every real REST response assertable: empty bodies (204, 201 with Location), non-JSON bodies, and response headers, which the DSL already accepts but nothing reads. Add a strictness dial per test or suite: `strict` stays the default, and `subset` checks only the listed fields, with order-insensitive arrays. Add a short path-and-operator list (`exists`, `contains`, `in`, `matches`) for what the 11 semantic matchers cannot say.

It ranks first because every test passes through it. Today a `DELETE` that returns 204 cannot be tested at all, and any additive response field breaks every test that does not list it. Hurl, Karate, runn and Tavern let a test assert only the fields it names; Hurl and Karate also handle non-JSON bodies. Only the schema half (ASSERT-004) is on the roadmap.

### 2. Tests that rerun against real environments (gaps 4–6)

Add always-run setup and teardown, generated values (for example `{{$uuid}}`, `{{$now}}`, random strings), and retry or poll-until with an interval and a per-request timeout.

The repo's own skills docs call "passes the first time, fails the second" the characteristic integration-suite bug, and list eventual consistency as having "no honest workaround". The trailing-DELETE cleanup trick also depends on gap 1, because a 204 cannot be asserted. Hurl, Venom, Tavern, runn and Karate ship retries; Hurl and Venom ship generators. Only teardown (FLOW-003) is on the roadmap.

### 3. Deeper mocks for component tests (gaps 7–9)

Add call verification (count and body), sequenced and stateful responses, delays and faults, and suite-level default stubs so a test declares only its delta.

This is where ConfIT is unique, so it builds a moat rather than chasing parity. The embedded WireMock.Net already supports delays, faults, scenarios and request recording, so most of the work is exposing existing capability. Today's stubs are static, and the same three-stub block is copy-pasted across six example files. MOCK-001 and MOCK-002 cover the first half; reuse is not on the roadmap.

### Next in line: a standalone CLI

TOOL-003 is the biggest adoption lever: without it a team needs a csproj, a fixture, a test class and a `<None Update>` entry per test file. It ranks below the three because it changes how ConfIT is distributed rather than what it can test. If reach beyond .NET teams is the goal, move it up. A cheaper first step is an MSBuild targets file shipped in the NuGet package that copies test files to the output, so "zero tests discovered" stops being the main onboarding trap.

## Fix first (not features)

Three defects and one licensing risk should be fixed before any of the features above, because each makes a test pass or fail for the wrong reason. Line numbers are as of `9280dd1`.

| Finding | Evidence | Effect |
| --- | --- | --- |
| `api.request.params` is never sent | `src/ConfIT/Runner/Http/TestHttpClient.cs:39` builds the URL from `Path` only; `Params` is read only by mock matching (`Runner/Mock/HttpMockServer.cs:55`) and variable injection. Unchanged since the first commit (`48f117f`). Listed as supported in `doc/test-file-format.md:56` and in the skills' field tables (`skills/confit-integration-tests/references/writing-tests.md:33`). | Query strings must go in `path`; agent-written tests silently omit them. |
| `api.response.headers` is never asserted | `BaseTest.Verify` (`src/ConfIT/BaseTest.cs:173-184`) checks status and body only; the sole reader of the field is `Variable/VariableInjector.cs:37`. Listed as supported in `doc/test-file-format.md:77`. | A test with `headers:` passes whatever the server sends. |
| An empty body (204) fails before the status check | `src/ConfIT/BaseTest.cs:133` calls `JToken.Parse(content)` on every response. Acknowledged only in the skills' reference docs (`skills/confit-integration-tests/references/writing-tests.md:21`), not in `doc/`. | A DELETE that returns 204 cannot be tested or used for cleanup. |
| FluentAssertions 8.10 or later is a hard dependency | `src/ConfIT/ConfIT.csproj`; bumped from 7.2 in commit `3643d00`; used on two lines (`BaseTest.cs:179` and `:183`); `CLAUDE.md` still lists 7.2.0. | v8 and later is under Xceed's license: free for non-commercial use, a paid subscription for commercial use (about $130 per developer per year in [secondary sources](https://www.infoq.com/news/2025/01/fluent-assertions-v8-license)†); v7 stays Apache-2.0. ConfIT is MIT, and [Xceed's FAQ](https://xceed.com/fluent-assertions-faq/) does not say whether transitive users are covered, so get a legal read. Cheap fix: use a plain exception at `BaseTest.Verify`, or pin 7.x. |

The first two match the "inert field" pattern that `.lattice/learnings/operational-learnings.md` already warns about.

## Roadmap alignment

Eight gaps (1, 2, 5, 6, 9, 10, 12, 15) have no item in `.lattice/requirements`, two (3, 14) are partly covered, and five (4, 7, 8, 11, 13) are planned.

- **Sequence FLOW-003 after gap 1.** Teardown calls are only useful once an empty 204 response can be asserted.
- **Pair ASSERT-004 with a subset mode.** A schema check covers structure; it does not let a test assert two values and ignore the rest.
- **Add what is missing.** Generated data, retry and poll-until, response headers, reusable fragments, per-test identities and non-JSON request bodies have no roadmap item.

Later, mostly planned already:

- Snapshot and record mode (DSL-001, DSL-003; Keploy)
- Contract testing (REACH-002; Specmatic)
- Negative-test generation (TOOL-006; Schemathesis)
- WebSocket, SSE, queue, gRPC and database assertions (INT-001, INT-003; Venom, runn, Karate)
- Latency assertions (ASSERT-005; Hurl `duration`, spec-api response time)
- NUnit and MSTest adapters (REACH-001)
- OpenAPI generation and validation (TOOL-001, ASSERT-004; runn, Specmatic, Schemathesis)

## What is verified and what is not

The code findings come from reading the code paths, git history and the repo's own docs; none was executed, because no .NET SDK was available. A unit test per finding would settle each.

- **Code findings:** gaps 1, 2, 10, 12 and 15, and every row under Fix first. Gaps 1, 4, 5, 6 and 10 are also acknowledged in the skills' reference docs.
- **Peer facts:** from each project's own docs or README. Items marked † rest on search results only. Where a page was thin, the claim was left out.
- **Ranking:** judgment, not usage data.
- **Repo state:** `main` at `9280dd1`, clean. This file is the only change the analysis made.

## Sources

Pages opened for this analysis:

- Hurl: [8.0 announcement](https://hurl.dev/blog/2026/04/27/announcing-hurl-8.0.0.html), [asserting responses](https://hurl.dev/docs/asserting-response.html), [manual](https://hurl.dev/docs/manual.html), [templates](https://hurl.dev/docs/templates.html)
- Karate: [README](https://github.com/karatelabs/karate), [releases](https://github.com/karatelabs/karate/releases), [1.5.2.RC2 README](https://raw.githubusercontent.com/karatelabs/karate/v1.5.2.RC2/README.md)
- [Tavern docs index](https://tavern.readthedocs.io/en/latest/), [Venom](https://github.com/ovh/venom), [runn](https://github.com/k1LoW/runn), [Step CI](https://github.com/stepci/stepci), [spec-api](https://spec-api.pages.dev), [Alba security](https://jasperfx.github.io/alba/guide/security.html)
- ConfIT signals: [Thoughtworks Radar](https://www.thoughtworks.com/radar/tools/confit), [NuGet](https://www.nuget.org/packages/ConfIT), [the author's post](https://dev.to/techygarg/i-got-tired-of-writing-the-same-api-test-200-times-so-i-built-a-library-3h86)
- Licensing: [Xceed Fluent Assertions FAQ](https://xceed.com/fluent-assertions-faq/)

Seen in search results only (pages not opened):

- Tavern [flow](https://tavern.readthedocs.io/en/latest/flow) (retries, delays) and its strict-matching docs ([HTTP](https://tavern.readthedocs.io/en/stable/http))
- [Bruno tutorial](https://blog.usebruno.com/bruno-tutorial), [Specmatic contract testing](https://docs.specmatic.io/contract_driven_development/contract_testing), [Schemathesis](https://pypi.org/project/schemathesis), [Keploy](https://keploy.io/record-replay-testing)
- WireMock.Net: [what it is](https://wiremock.org/dotnet/what-is-wiremock-net/), [faults](https://wiremock.org/dotnet/faults/)
- [InfoQ on the FluentAssertions v8 license](https://www.infoq.com/news/2025/01/fluent-assertions-v8-license)
