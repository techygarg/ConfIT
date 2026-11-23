---
feature: Failures That Show the Request
requirement_doc: .lattice/requirements/features/assert-010-failure-request-diagnostics.md
created: 2026-11-23
status: complete
---

# ASSERT-010 — Failures That Show the Request

> When a test fails after a request was attempted, the console shows what was sent (method, absolute URL, headers, body), what came back (status, headers) and how long it took, plus a ready-to-paste `curl`. Secrets in headers are masked everywhere they could be printed. Passing and skipped tests print nothing extra.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 9. Security-sensitive: the block prints request data into CI logs, so the `secure-coding` atom applies at the capture and render boundary.

## Design: Level 1 -- Capabilities

Taken from [assert-010-failure-request-diagnostics.md](../requirements/features/assert-010-failure-request-diagnostics.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `HeaderRedactor` | new, internal | `src/ConfIT/Runner/Http/HeaderRedactor.cs` | Decides whether a header name is secret (defaults, the auth provider's header, configured names) and returns `***` for its value | none; sits beside the exchange that uses it |
| `HttpExchange` | new, internal | `src/ConfIT/Runner/Http/HttpExchange.cs` | Records one request and its response for diagnostics, masking header values as they are recorded | none |
| `TestHttpClient` | modified | `src/ConfIT/Runner/Http/TestHttpClient.cs` | New internal `Execute(TestApi, HttpExchange)` records into the exchange; the public `Execute(TestApi)` delegates and keeps its behaviour; exposes the auth provider's header name | existing class |
| `FailureDiagnostics` | new, internal | `src/ConfIT/Reporting/FailureDiagnostics.cs` | Renders the exchange as console lines: request, response, elapsed time, `curl` | `TestColor`, the existing console channel |
| `BaseTest.RunTest` | modified | `src/ConfIT/BaseTest.cs` | Creates the exchange before the request; in the existing `catch`, when a request was attempted, adds the rendered block to the console buffer, then rethrows unchanged | existing catch block |
| `SuiteConfig.RedactHeaders` and the two config classes | modified | `Config/SuiteConfig.cs`, `ComponentConfig.cs`, `IntegrationConfig.cs`, `Extension/SuiteConfigurationExtensions.cs` | `redactHeaders` list under `component:` and under each integration environment | existing per-environment settings such as `auth` |
| `BaseTest.ConsoleWriter` | new, internal | `src/ConfIT/BaseTest.cs` | Where the buffered console lines go (default: `Console.Out`); the seam the pipeline harness uses to read the output without swapping the process-wide console | the `Console.WriteLine` in `RunTest`'s finally |

Challenged and rejected: a public exchange type or a public `Execute` overload (nothing outside the assembly needs it; the public API stays as it is); putting the block in the exception message (the spec says console, and FIX-003's message is the assertion text); masking at render time only (raw secrets would sit in the recorder and any future output path would have to remember to mask); a mutable global redaction list.

```mermaid
graph TD
    BaseTest -->|creates| HttpExchange
    BaseTest -->|Execute api, exchange| TestHttpClient
    TestHttpClient -->|records into| HttpExchange
    HttpExchange --> HeaderRedactor
    BaseTest -->|on failure| FailureDiagnostics
    FailureDiagnostics --> HttpExchange
    FailureDiagnostics --> TestColor
    BaseTest --> SuiteConfig
```

Dependency direction: `Reporting` (`FailureDiagnostics`) depends on `Runner.Http` (`HttpExchange`); `HttpExchange`, `HeaderRedactor` and `TestHttpClient` depend on nothing in `Reporting`, so there is no namespace cycle; nothing in `Matching` changes.

## Design: Level 3 -- Interactions

```mermaid
sequenceDiagram
    participant R as BaseTest.RunTest
    participant C as TestHttpClient
    participant X as HttpExchange
    participant F as FailureDiagnostics
    R->>R: redactor = HeaderRedactor(defaults + auth header + config.RedactHeaders)
    R->>X: new HttpExchange(redactor)
    R->>C: Execute(api, exchange)
    C->>X: record method, absolute URL, masked request headers, body text
    C->>C: start timer, SendAsync
    alt response arrives
        C->>X: record elapsed, status, masked response headers
    else transport failure
        C->>X: record elapsed only
        C-->>R: exception propagates
    end
    R->>R: verify, extract, save ... any of these may throw
    R->>F: catch: Render(exchange) when exchange.RequestAttempted
    F-->>R: console lines (request, response, elapsed, curl)
    R->>R: add lines to the console buffer; rethrow the original exception
```

Rules:
1. **A request is "attempted"** once `SendAsync` is about to run. A failure before that (undefined variable, unknown matcher, unsupported method) records nothing and prints no block.
2. **Masking happens when a header is recorded.** The exchange never holds a secret header value; `FailureDiagnostics` and the `curl` line read masked values only. Name matching is case-insensitive; the masked value is the whole value replaced by `***`.
3. **Masked names**: `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, the header the auth provider reports (`IAuthTokenProvider.HeaderKey()`), and every name in `redactHeaders`.
4. **Recorded headers are those on the request as sent** (request and content headers, plus the client's defaults, which `HttpClient` merges in during the send) and those on the response (response and content headers). Nothing is added or "fixed".
5. **The body is recorded as text before the send** (the request content may be disposed afterwards); bodies and URLs are printed as sent, unmasked, as the spec says.
6. **The block** is `Request`, then `Response` when there is one (status and headers; omitted for a transport failure), `Elapsed` in milliseconds, and `curl`. `curl` quotes every argument in single quotes with embedded `'` written as `'\''`, so a body containing a quote stays one shell argument; `Content-Length` and `Host` are left out of `-H`.
7. **Output path**: the existing structured console buffer, flushed in the `finally`, never `ITestOutputHelper`. A passing or skipped test never reaches the `catch`, so its output is unchanged.
8. **The exception is rethrown with `throw;`**, so its type, message and stack are those of the original failure.

## Design: Level 4 -- Contracts

```csharp
namespace ConfIT.Runner.Http;

internal sealed class HeaderRedactor
{
    internal const string Mask = "***";
    internal HeaderRedactor(IEnumerable<string>? configured, string? authHeaderName);   // defaults always included
    internal bool IsSecret(string headerName);
    internal string Redact(string headerName, string value);                          // Mask for a secret name, else value
}

internal static class FailureDiagnostics
{
    /// <returns>The console lines of the failure block; empty when no request was attempted.</returns>
    internal static IReadOnlyList<string> Render(HttpExchange exchange);
}
```

```csharp
namespace ConfIT.Runner.Http;

internal sealed class HttpExchange
{
    internal HttpExchange(HeaderRedactor redactor);
    internal bool RequestAttempted { get; }
    internal string? Method { get; }
    internal string? Url { get; }                               // absolute, query string included
    internal IReadOnlyList<(string Name, string Value)> RequestHeaders { get; }     // values already masked
    internal string? RequestBody { get; }
    internal TimeSpan Elapsed { get; }
    internal int? ResponseStatus { get; }                       // null: no response (transport failure)
    internal string? ResponseReason { get; }
    internal IReadOnlyList<(string Name, string Value)> ResponseHeaders { get; }    // values already masked
    // recording members used by TestHttpClient: BeginRequest(...), RecordResponse(...), Complete(elapsed)
}

public class TestHttpClient
{
    public Task<HttpResponseMessage> Execute(TestApi testApi);                       // unchanged contract; delegates
    internal Task<HttpResponseMessage> Execute(TestApi testApi, HttpExchange exchange);
    internal string? AuthHeaderName { get; }                                          // IAuthTokenProvider.HeaderKey(), or null
}

namespace ConfIT.Config;

public class SuiteConfig { public List<string> RedactHeaders { get; set; } = new(); }
public sealed class ComponentConfig   { public List<string>? RedactHeaders { get; set; } }
public sealed class IntegrationConfig { public List<string>? RedactHeaders { get; set; } }

public abstract class BaseTest { internal TextWriter? ConsoleWriter { get; set; } }   // null: Console.Out
```

`suite.config.yaml`:

```yaml
component:            # and under each integration environment
  redactHeaders:
    - X-Internal-Secret
```

Block layout (what the tests pin, uncoloured text): a heading line, `POST <absolute url>`, one `name: value` line per request header, the body, then `<status> <reason> in <n> ms` with its masked headers (or `no response: <exception type>` after a transport failure and the elapsed time), then `curl -X POST '<url>' -H '<name: value>' ... --data-raw '<body>'`.

Every Level 3 interaction maps to a Level 4 interface; each interface is owned by one Level 2 component.

## Design Summary

**Components and locations:** `Runner/Http/HeaderRedactor.cs`, `Reporting/FailureDiagnostics.cs`, `Runner/Http/HttpExchange.cs`, `TestHttpClient` (internal overload, `AuthHeaderName`), `BaseTest.RunTest` catch block and `ConsoleWriter` seam, `SuiteConfig.RedactHeaders` plus the two config classes and `ToSuiteConfig`.

**Key contracts:** the masked-at-capture rule, the default masked set, the block layout, the `curl` quoting rule, `redactHeaders` under `component:` and each integration environment.

**Architectural constraints:** public API unchanged (`TestHttpClient.Execute(TestApi)` keeps its contract; additions are internal or new members); console channel only; exception type preserved; no new package.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with requirement spec — no overrides.

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec; the user delegated decisions. | Run policy. | — |
| 2026-11-23 | [Level 2] The exchange recorder and the overload are internal. | Nothing outside the assembly needs them, and the spec forbids growing `TestHttpClient`'s public API beyond overloads; an internal overload satisfies it with no new public surface. | A public `HttpExchange` (surface for no consumer). |
| 2026-11-23 | [Level 2] Masking happens at capture, not only at render. | Secure-coding: the safest place to remove a secret is before it is stored; then no later output path (console, a future report, a failure message) can leak it by forgetting to mask. | Mask when rendering (one forgotten call site leaks). |
| 2026-11-23 | [Level 2] The block goes to the console buffer, not into the exception message. | The spec fixes the channel and says the exception "keeps its original type"; putting a multi-line request into every assertion message would also duplicate it in the xUnit failure report, the duplication the console channel exists to avoid. | Append to `ConfITAssertionException` (changes every message; duplicate output). |
| 2026-11-23 | [Level 3] The request body is captured as text before the send. | `HttpClient` may dispose the request content after sending, so reading it afterwards is unsafe. | Re-reading the content (race with disposal). |
| 2026-11-23 | [Level 3] The block prints the headers on the request as sent, including content headers and the client's defaults, and leaves `Content-Length`/`Host` out of the `curl`. | The spec says the block prints what was actually sent; `curl` computes length and host itself, and sending a stale `Content-Length` would break a replay. | Print only the headers the test lists (hides the auth header). |
| 2026-11-23 | [Level 4] `redactHeaders` lives on `ComponentConfig` and `IntegrationConfig` as `List<string>?`, mapped to `SuiteConfig.RedactHeaders` (the spec's decision). | Those sections already hold per-environment request settings such as `auth`. | A top-level key (no per-environment control). |
| 2026-11-23 | [Level 4] An internal `BaseTest.ConsoleWriter` property replaces direct `Console.WriteLine` in the flush. | The pipeline harness needs to read the output; swapping `Console.Out` is process-wide and would race with the other parallel test classes. The default (`null` → `Console.Out`) keeps the behaviour. | `Console.SetOut` in tests (races). |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Implementation] `HeaderRedactor` lives in `Runner/Http/`, next to `HttpExchange`, not in `Reporting/` as first drawn. | Review warning: `HttpExchange` (Runner) used `HeaderRedactor` (Reporting) while `FailureDiagnostics` (Reporting) used `HttpExchange`, a namespace cycle. With the redactor beside the exchange, `Reporting → Runner.Http` is the only direction. | Keep it in `Reporting` (cycle). |
| 2026-11-23 | [Implementation] An empty request path has no `RequestUri`; the report then shows the base address. | Found by the existing `HttpClientTests.Execute_EmptyPath_SendsToBaseUrl` failing on the first version (`NullReferenceException` in the absolute-URL helper); covered now by `Run_EmptyPathAgainstTheBaseUrl_PrintsTheBaseUrlAsTheRequestUrl`. | — |
| 2026-11-23 | [Implementation] Proof beyond the stub: with the component example's expected status sabotaged (201 → 200) and detailed logging on, the real in-process `HttpClient` run prints the block — absolute URL, the headers actually sent with the computed `Content-Length`, the response status and `Location`, and the `curl` line. Note: `dotnet test --logger console;verbosity=minimal` (the `make` default) hides a test's console output, so read failures with `TEST_OPTS='--logger "console;verbosity=detailed"'`. | AC evidence; and a usability fact for the docs. | — |
| 2026-11-23 | [Implementation] Gate on the finished tree: 7 stages passed — unit 580 on both frameworks (baseline 543), component 35, applauncher 7, integration 44 + rerun pass, pack. | — | — |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

- [ ] Should `${ENV_VAR}` values injected into bodies or query strings be masked? Not decided here (the spec's non-blocking question): bodies and URLs are printed as sent and the docs advise keeping secrets in headers. For the maintainer.

## Constraints

- No output path may carry an unmasked header secret; masking is applied before the value is stored.
- Passing and skipped tests print exactly what they printed before.
- The original exception reaches the test runner unchanged.
- Negative paths are proven in the pipeline harness; no example YAML applies.

## Key Files

- `src/ConfIT/Reporting/FailureDiagnostics.cs`; `src/ConfIT/Runner/Http/HeaderRedactor.cs`, `HttpExchange.cs`, `TestHttpClient.cs`; `src/ConfIT/BaseTest.cs`
- `src/ConfIT/Config/SuiteConfig.cs`, `ComponentConfig.cs`, `IntegrationConfig.cs`; `src/ConfIT/Extension/SuiteConfigurationExtensions.cs`
- `test/ConfIT.UnitTest/Reporting/`, `test/ConfIT.UnitTest/Pipeline/FailureDiagnosticsPipelineTests.cs`, `PipelineHarness.cs`
- Docs: `doc/failure-output.md`, `doc/suite-setup.md`, the skills' troubleshooting references, `CHANGELOG.md`, `CLAUDE.md`
