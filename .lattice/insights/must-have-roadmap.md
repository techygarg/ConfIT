# ConfIT must-haves (all but the CLI): implementation plan

> **Run status:** delivered — see [must-have-run-ledger.md](./must-have-run-ledger.md) (commits, counts), [decisions-for-review.md](./decisions-for-review.md) and [deferred-must-haves.md](./deferred-must-haves.md).

## Context

The ConfIT roadmap built in this session ranks 15 must-haves. It comes from `.lattice/insights/competitive-analysis.md` and was published as the "ConfIT Roadmap" artifact. The 15th, TOOL-003 Standalone CLI, is **excluded**.

The other 14 do four things:
- close three proven bugs and a licence risk;
- complete the response model;
- make suites rerunnable against real environments;
- deepen the component-test mocks.

The ranked list is not in the repository yet; only its source analysis is, untracked. The first commit therefore adds this plan as `.lattice/insights/must-have-roadmap.md`, together with the analysis (committed at your request).

**Outcome:** one branch with 14 one-feature commits. Each feature:
- fits the existing pipeline architecture;
- is proven by unit tests and by the `example/` component and integration suites;
- has passed an independent Lattice review and a full green verification run.

A feature that cannot meet that bar is skipped and written up, never guessed.

## 1. Must-haves in scope

| # | ID | Feature | Wave | Size | Depends on | Lattice flow (§3.7) | Risk |
|---|---|---|---|---|---|---|---|
| 1 | FIX-001 | Send `api.request.params` | 1 Trust | S | – | bug | low |
| 2 | FIX-002 | Empty and bodyless responses (204) | 1 | S | – | bug | low |
| 3 | FIX-003 | Drop FluentAssertions 8; report every failure | 1 | S–M | 2 | foundation | low–med |
| 4 | TOOL-008 | Auto-copy test files from the NuGet package | 1 | S | – | feature | med |
| 5 | ASSERT-006 | Response header assertions | 2 Response | S | 3 | feature | low–med |
| 6 | ASSERT-007 | Subset matching, unordered arrays | 2 | M | 3 | feature + checkpoint | med |
| 7 | ASSERT-008 | Assertion expressions and more matchers | 2 | M | 6 | feature + checkpoint | med |
| 8 | ASSERT-009 | Non-JSON response bodies | 2 | M | 2, 7 | feature + checkpoint | med |
| 9 | ASSERT-010 | Failures that show the request | 2 | S | 1, 3 | feature | low–med |
| 10 | FLOW-005 | Generated data and test variables | 3 Rerun | S–M | – | feature | med |
| 11 | FLOW-003 | Always-run teardown and suite hooks | 3 | M | 2, 10 | feature + checkpoint | high (suite hooks) |
| 12 | FLOW-006 | Retry, poll-until, delay, timeout | 3 | M | 3, 7 | feature + checkpoint | med |
| 13 | MOCK-001 | Verify outbound calls, sequence responses | 4 Mocks | M | 3 | feature + checkpoint | med–high |
| 14 | MOCK-002 | Delays, faults, non-JSON stubs | 4 | M | 13 | feature + checkpoint | med |
| – | ~~TOOL-003~~ | ~~Standalone CLI~~ | – | – | – | **excluded** | – |

FIX-003 also delivers most of ASSERT-003 (Soft Assertions), a nice-to-have.

## 2. How Phase 2 meets your ground rules

- **Branch.** `feat/must-have-roadmap`, cut from `main` @ 9280dd1. Nothing is pushed unless you ask.
- **Step 0.** `make ci` must pass on `main`, now including net9.0. I record its duration and the per-suite test counts, which become the ledger baseline.
- **One commit per must-have.** Each commit carries:
  - code and unit tests;
  - new numbered YAML cases in the example suites;
  - any example-service change it needs;
  - docs, skills references, tools, the CLAUDE.md DSL section;
  - its context doc and a CHANGELOG entry under "Unreleased" (with Breaking/Changed notes).

  Two chore commits frame the run (§6).
- **Full suite before every commit.** The verification runner runs `make build`, `unit` (net9.0 and net10.0), `component`, `component.applauncher`, `skills` and `integration`, plus `pack.check` once TOOL-008 adds it.
  - The implementer runs it before committing, and I re-run it independently before merging.
  - Per-suite test counts may only grow.
  - No test is skipped, edited to pass, or weakened.
- **Lattice wherever it applies.** The flows are in §3.7. Autonomy comes from run-scoped `additional_instructions` in `.lattice/config.yaml`, the Lattice-native override, which is removed at the end.
- **Model.** Every Phase 2 agent (implementer, reviewer, verifier) runs on **Sonnet**, per your instruction. I can't switch my own model. To make the orchestration Sonnet too, switch with `/model` before approving.
- **Deferral.**
  - Skipped items go in `.lattice/insights/deferred-must-haves.md`, next to the roadmap. `doc/` would put them on the public docs site, and the skills read it.
  - The spec gets `status: deferred`, and its epic gets a "Deferred Items" line.
  - Each entry records the challenge, the options considered, any shortcut taken or rejected, and the architectural question for you.
  - Dependents are marked blocked, not built on a guess.
- **Prerequisites.**
  - Network access for NuGet: FluentAssertions 7.2.0 is not in the local cache.
  - `make`, `dotnet`, `git`, `python3` and `bash` must be allowed for the sub-agents in the worktree. Approve them once when prompted, or I add allow rules at the start of Phase 2.

## 3. Cross-cutting design

**3.1 Verification foundation (FIX-003)**
- `BaseTest.Verify` keeps its protected virtual signature.
- An internal `Matching/ResponseVerifier` collects every failure as a `VerificationFailure`, and `Verify` throws one public `ConfITAssertionException` (root namespace).
- Matching stops mutating its inputs. Today it changes the expected body in place, and retries and diagnostics need the original.
- Every semantic failure is reported, not only the first, and an absent semantic field becomes a failure instead of a thrown error.
- A pattern mismatch gets its own failure line instead of a bare `<absent>` diff.
- JsonDiffPatch text diffs switch to Simple mode, because 50+ character strings are mislabelled today.
- `MatchResult` gains an init-only `Failures` property.
- Public APIs only gain overloads, never optional parameters.

Every later check plugs into `ResponseVerifier`.

**3.2 Response handling.** An internal `ResponseBodyReader` replaces `BaseTest.cs:132-133`:
- in FIX-002, an empty body becomes JSON null;
- in ASSERT-009, it gains body kinds (JSON, XML as converted JSON, text as a string token).

`ITestProcessor.After`, `Log`, `Verify` and `SaveApiResponse` keep their JToken shapes.

**3.3 One response document (RD).** `{body, bodyText, headers, statusCode}` is extracted from `VariableExtractor` and shared by `extract`, header checks and `matcher.assert`, all using `extract`'s JSONPath (`$.body.id`, `$.headers['location']`).
- RD keeps `extract`'s current header semantics (lower-cased names, first value), so `extract` does not change.
- Header equality checks (ASSERT-006) compare the raw values joined with `", "`.

**3.4 Compile early, resolve late** (the "compile sugar at hydration" learning):
- `teardown:` is compiled in `TestReader` into trailing rows. They carry an internal marker property and keep the 3-column `(testName, JToken, sourceFile)` shape consumers' `[MemberData]` relies on.
- Generators and `vars` resolve in `VariableInjector`. Generator detection runs before the `{{Test.var}}` dot split, and a test's own vars take local precedence.

**3.5 Harnesses**
- **Pipeline harness H.** A unit-test project fixture, created in FIX-002: a `BaseTest` subclass, a stub HTTP handler, a real WireMock on `TestPort.GetFree()`, and GUID test names (the variable and dependency stores are singletons).
  - It is where every **negative path** is proven: failure output, both-failures reporting, redaction, retry exhaustion, mock-verify and strict errors.
  - These can't live in the examples:
    - the example suites must pass;
    - a second example test class gets a second fixture, which would relaunch AppLauncher on 5170;
    - classes run in parallel, so port 8888 would clash;
    - the skills copy the examples as templates.
- **The examples prove every positive path end to end**, in component and integration, with new numbered block-style YAML files per suite.
- **Example-service additions** (all additive):
  - `GET /api/user/search?email=&minAge=`
  - `DELETE /api/user/{id}` (204/404)
  - a `Created` result with `Location` on `POST /api/user`
  - static text and XML endpoints on `SomeMoreExamplesController`
  - a count-based jobs endpoint (done on the third read) and a slow endpoint
  - in the dependency provider: a configurable timeout, one retry on 5xx, and 502/504 error mapping

  Existing example expectations are never edited. `01-user-lifecycle.yaml` never gains a teardown, because files 03, 04 and the JSON reference read its `test@test.com` user. No suite default ever turns on subset mode, because that would weaken the 56 existing tests.
- **Rerun proof.** User.Api wipes its database only at process start. So `make integration` gains a second `TEST_TAGS=rerunnable` pass against the same running services: generated data (FLOW-005) and teardown (FLOW-003) must make it pass.
- **Mock features.** The integration suite has no mocks by design, so the AppLauncher suite (User.Api as a real process plus WireMock) is the out-of-process proof. Integration must stay green after the provider change.

**3.6 Tools and docs stay in sync in the same commit**
- `tools/check-testcases.py` must report 0 errors on all three suites in every commit. Each feature changes exactly the rule it needs. Today the checker:
  - requires `api` on every top-level key;
  - errors on a missing `body`;
  - reports `vars` as never extracted;
  - sorts hook files after tests.
- New vocabularies (built-in matchers, operators, generators) are declared as `["name"] =` dictionaries in `src/`, so the checker reads them rather than hardcoding names.
- New YAML is block-style. Locally the checker uses its subset parser, because PyYAML is absent here.
- `verify-suite.sh`'s first-match `mode:`/`settings:`/`command:` greps are scoped to the `startup` block.
- Stale limitation lines in `doc/`, `skills/*/references/`, the SKILL.md files and the CLAUDE.md DSL section are fixed in the commit that removes the limitation.
- The three pipeline-order docs are kept in step whenever `RunTest`'s order changes: `doc/test-execution-flow.md`, CLAUDE.md "Core Components" and `.lattice/insights/architecture.md` "Current Architecture".
- A new `doc/` page is added to `website/sidebars.js` and `doc/doc-strategy.md`, and every new snippet ends with a "📄 Live example:" link.

**3.7 Lattice flows, step by step**
- **Specs (C0).** `requirement-forge` in autonomous mode, one session, writes all 11 feature specs (TOOL-008, ASSERT-*, FLOW-*, MOCK-*) to `.lattice/requirements/features/`. The ACs come from §4. Step 6 is skipped, because regenerating the epic tables would erase planned rows that have no spec file. FIX items have no spec; their bug-fix or design context docs suffice.
- **Feature flow:**
  1. `design-blueprint` creates `.lattice/context/<id>.md` and walks to Level 4. The `architecture` atom is pointed at `.lattice/insights/architecture.md` "Recommended Direction" through the run policy; there is no `paths.architecture` today, so it would otherwise fall back to clean-architecture defaults.
  2. **Design checkpoint** (features marked "checkpoint"). The implementer stops after Level 4. I check the contracts against this plan and the earlier features, then send go or defer. The approval is logged in the Decisions Log.
  3. `code-forge` in full autonomy builds inside-out, with `clean-code`, `test-quality`, `architecture` and, at trust boundaries, `secure-coding` self-checks.
  4. Verification.
  5. `review` by a separate reviewer agent.
  6. Learning candidates go into the report.
- **Bug flow** (FIX-001, FIX-002): `bug-fix` Steps 1–7 (bug contract, red regression test, preservation baseline, minimal fix, non-regression proof, context-doc capture), then steps 4–6.
- **Foundation flow** (FIX-003):
  1. `design-blueprint` at Level 4 (the `VerificationFailure`, `ConfITAssertionException` and `ResponseVerifier` contracts);
  2. `refactor-safely` Step 4: characterization of today's Verify outcomes in H;
  3. `code-forge`, then steps 4–6.
- **Throughout:**
  - `knowledge-priming` via the knowledge base, which points at CLAUDE.md (refreshed in C0);
  - `context-anchoring`, appending decisions;
  - `collaborative-judgment`: a call the plan doesn't settle becomes a deferral, never a silent guess.

## 4. Per-feature plans

Each feature lists acceptance criteria (AC), architecture fit, tests and what they prove, and the deferral trigger. Shorthand: U = unit, H = pipeline harness, C = component, AL = AppLauncher, I = integration.

**1. FIX-001 Send `api.request.params`.**
- **AC:**
  - params are injected, URL-encoded and appended, joined with `&` to an existing query;
  - null or empty params change nothing;
  - mock-side matching is unchanged.
- **Fit:** a private URI builder in `TestHttpClient.Execute`. Add secure-coding for the encoding.
- **Tests:**
  - U: encoding and merging, red before the fix.
  - C+I: `SearchUser_ByQuery` on the new search endpoint creates a user, then finds it via `params`. It fails before the fix, which proves params reach a real controller in-process and out of process.
  - The test value avoids `+`, because the example provider builds its own query unencoded.
- **Defer if:** not expected.

**2. FIX-002 Empty and bodyless responses.**
- **AC:**
  - empty or whitespace becomes JSON null, and the status is always checked;
  - an omitted or null `body` means "expect empty";
  - a JSON response against an omitted body fails with "expected an empty body";
  - `body: {}` against an empty response fails;
  - a non-JSON body gives a readable failure, not `JsonReaderException`;
  - headers and status can be extracted from a 204;
  - `SaveApiResponse` skips empty bodies.
- **Fit:** `ResponseBodyReader`; null handling in matching.
- **Tests:**
  - U, plus H (created here): 204 passes; 204 with `body: {}` fails; 200 without a `body` fails.
  - C+I: create → `DeleteUser` (204, no body) → `GetDeletedUser` (404), which proves the deletion really happened.
- **Tools:** the checker's "no body" error becomes a warning, raised only for 2xx statuses other than 204.
- **Defer if:** not expected.

**3. FIX-003 Drop FluentAssertions 8; report every failure.**
- **AC:**
  - no FluentAssertions in `ConfIT.csproj` or the nuspec, and nothing in `src/` references FA or xUnit;
  - one `ConfITAssertionException` lists the status failure, every semantic and pattern failure, and the diff;
  - the §3.1 behaviour changes hold;
  - pass/fail outcomes and public signatures are unchanged;
  - `ConfIT.UnitTest` references FluentAssertions 7.2.0 (Apache-2.0); the unit tests use only FA 7 APIs.
- **Tests:**
  - H: characterization first, then the new behaviour.
  - A pack check proves FA is gone from the nuspec.
  - Existing C and I cases stay green with no edits.
- **Docs:** `failure-output.md`, and the CLAUDE.md dependency table.
- **Defer if:** FA 7.2.0 cannot be restored, or the swap forces a public API change.

**4. TOOL-008 Auto-copy test files.**
- **AC:**
  - the `.nupkg` contains `build/` and `buildTransitive/ConfIT.targets`;
  - a clean package consumer copies `TestCase/**` (`.yaml`, `.yml`, `.json`, `.graphql`) and `suite.config.yaml` with no `<None Update>` entries;
  - the targets `Update` both None and Content items;
  - explicit entries still work;
  - opt-out and folder-list properties work;
  - both validators accept either setup.
- **Fit:**
  - a new `make pack.check` packs a unique prerelease version;
  - it builds a committed consumer fixture that sits outside both solutions;
  - it asserts the copied files, then purges that version from `~/.nuget/packages`.
- **Example change:** User.IntegrationTests imports the targets explicitly (a ProjectReference ignores `buildTransitive`) and drops all 15 entries; it must still discover all 29 tests. Component and AppLauncher keep explicit entries as the manual pattern.
- **Docs:** suite-setup, `example/README.md` (structural item 4, plus a demo-specific row for the import), the three SKILL.md files and troubleshooting.
- **Defer if:** a clean consumer still needs per-file entries on either SDK, or the check can't be made deterministic.

**5. ASSERT-006 Response header assertions.**
- **AC:**
  - every header in `api.response.headers` is compared:
    - case-insensitive names, including content headers;
    - raw values joined with `", "`, after injection;
  - `Content-Type` is compared by media type when the expectation has no parameters;
  - `~` (null) asserts the header is absent;
  - `matcher.headers.pattern` and `.semantic` reuse the existing regex and semantic registry;
  - header failures join the single failure list.
- **Fit:** a new `HeaderMatcher`; RD extracted here.
- **Tests:**
  - U.
  - C+I:
    - media type;
    - `Location` pattern;
    - `X-Powered-By` absent (not `Server`, which only Kestrel sends);
    - extract `$.headers.location`, then `GET {{location}}`, which proves the header is real.
  - H: a wrong header is reported.
- **CHANGELOG:** headers are now enforced.
- **Defer if:** the header DSL would collide with ASSERT-008's.

**6. ASSERT-007 Subset matching and unordered arrays.**
- **AC:**
  - `matcher.mode: subset` ignores extra fields recursively and keeps array lengths;
  - `strict` stays the default; a suite default lives at `<section>.matcher.{mode,arrayOrder}`, and the test's own setting wins;
  - `arrayOrder: any` matches arrays as multisets, including duplicates and nesting, in both modes;
  - array moves are rendered properly in `DeltaFormatter`.
- **Fit:**
  - `ResultMatcher` pipeline: matchers, then bipartite alignment, then the prune, then the diff;
  - config through ComponentConfig/IntegrationConfig, `Validate`, `ToSuiteConfig` and `SuiteConfig`.
- **Tests:**
  - U matrix.
  - C+I:
    - subset on a user;
    - `/api/examples/1` with the expected array reversed;
    - nested subset with any-order.
  - H: subset still reports a wrong named field.
- **Defer if:** failure output can't stay field-level under any-order matching.

**7. ASSERT-008 Assertion expressions and more matchers.**
- **AC:**
  - `matcher.assert` entries `{path, operators}` run over RD;
  - operators: `exists`, `eq`, `ne`, `gt`, `gte`, `lt`, `lte`, `contains`, `in`, `matches`, `startsWith`, `endsWith`, `count`, `each`;
  - several operators in one entry must all pass;
  - a path that selects several values without `each` is a definition error;
  - operand values are variable-injected;
  - body values an assertion selects are removed from the strict diff, as semantic matchers do today;
  - new built-ins `contains`, `startsWith`, `oneOf`, `isUrl` and `isBoolean` share the operator code.
- **Fit:** an `AssertRule` model and `Matching/AssertionEvaluator`.
- **Tests:**
  - U for each operator.
  - C+I on `/api/examples/1` and `/3`, a header `startsWith`, and `eq "{{userId}}"`.
  - H: the failure lists path, operator, expected and actual.
- **CHANGELOG:**
  - a custom matcher with the same name as a new built-in now throws;
  - correct the line at `CHANGELOG.md:65`, which says `isUrl` shipped.
- **Defer if:** the claiming rule can't be reconciled with subset and ignore.

**8. ASSERT-009 Non-JSON response bodies.**
- **AC:**
  - the body kind comes from `Content-Type`;
  - text is exposed at `$.body`;
  - XML is converted to JSON, with the raw text at `$.bodyText`;
  - `bodyText:` is an exact match; contains and matches go through `assert` on `$.bodyText` (one idea, not two);
  - a JSON content type carrying invalid JSON gives a failure, not an exception;
  - `SaveApiResponse` writes `.txt` or `.xml` without changing its signature.
- **Tests:**
  - U for kinds and XML edge cases.
  - C+I on the static text and XML endpoints.
  - H: a JSON expectation against a text response is reported clearly.
- **Defer if:** XML's single-element-versus-array ambiguity makes `body:` untrustworthy. Then ship text plus XML-as-text, and ask "XPath or converted JSON?".

**9. ASSERT-010 Failures that show the request.**
- **AC:**
  - on any failure, assertion or transport, print the method, absolute URL, request headers and body, status, response headers, elapsed time and a ready-to-paste `curl`;
  - mask `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, the auth provider's header and the configured `redactHeaders`, everywhere including `curl`;
  - passing tests print nothing extra;
  - other exception types are preserved.
- **Fit:** an exchange record from a new `TestHttpClient` overload; `Reporting/FailureDiagnostics`. Add secure-coding.
- **Tests:**
  - H: the token never appears and `***` does; transport failures are covered.
  - C and I only confirm that passing output is unchanged.
- **Defer if:** not expected.

**10. FLOW-005 Generated data and test variables.**
- **AC:**
  - generators: `{{$uuid}}`, `{{$now}}`, `{{$now(+1d)}}`, `{{$timestamp}}`, `{{$randomInt(a,b)}}`, `{{$randomString(n)}}`, `{{$randomEmail}}` (`…@example.com`) and `{{$runId}}`;
  - a value that is exactly one generator keeps its type;
  - each occurrence is fresh, except `$runId`, which is stable per process and can be overridden with `CONFIT_RUN_ID`;
  - `vars:` are evaluated once per test, in order, and stored even if the test fails, so teardown can use them;
  - a test's own vars take local precedence, and other tests reach them as `{{Test.var}}`.
- **Tests:**
  - U.
  - C+I: a `rerunnable`-tagged file whose generated email also feeds the component mocks.
  - The second `make integration` pass is the rerun proof.
- **Defer if:** local precedence would need `VariableStore` semantics changes.

**11. FLOW-003 Always-run teardown and suite hooks.**
- **AC:**
  - a file's `teardown:` steps run after its tests whenever at least one of them ran, bypassing tag and name filters;
  - a step is skipped with a reason when a variable is undefined or its own `depends` didn't pass;
  - a teardown failure is its own row;
  - suite `hooks.setup` and `hooks.teardown` reference DSL files (config loading expands `${…}` eagerly and skips lists, so inline steps can't work); they run before the first test and at dispose, before the summary;
  - a failed setup disposes the infrastructure;
  - rows stay 3-column, and `teardown` becomes a reserved top-level key.
- **Fit:**
  - `TestReader` adds trailing rows carrying an internal marker;
  - a lifecycle gate in `BaseTest.Execute`;
  - an internal `SuiteHookRunner : BaseTest`, disposed before tests start so port 8888 is free;
  - try/catch cleanup in the bootstrapper.
- **Tests:**
  - U and H.
  - C+I: a new file whose teardown DELETEs (204), followed by a 404 GET; the rerun pass proves cleanup.
  - Integration hooks create and delete a suite user that one test reads.
- **Partial-delivery policy (approve with this plan):** if suite hooks hit the trigger below, FLOW-003 ships file-level teardown only and is reported as compromised, with the question "make a public step runner?".
- **Defer if:** suite hooks need changes to BaseTest's protected surface or to consumer fixtures.

**12. FLOW-006 Retry, poll-until, delay and timeout.**
- **AC:**
  - `api.retry: {attempts, intervalMs}` re-sends and re-verifies until the test's own verification passes, and the final failure reports the attempt count;
  - verification failures, transport errors and timeouts are retried; DSL and variable errors are not;
  - injection, mocks and vars happen once, and so do extract and save;
  - `delayBeforeMs` and `delayAfterMs` are supported;
  - `api.request.timeoutMs` can't exceed HttpClient's own timeout.
- **Fit:** a `CancellationToken` overload of `TestHttpClient.Execute`.
- **Tests:**
  - H for exhaustion and timeout.
  - C+I on the jobs endpoint, which is done on the third read (deterministic, not time-based), plus the slow endpoint with `timeoutMs`.
- **Defer if:** what `ITestProcessor.After` means across attempts can't be settled.

**13. MOCK-001 Verify outbound calls, sequence responses.**
- **AC:**
  - `verify:` checks the call count (n, 0, or a min/max range), optionally with body and headers;
  - `responses:` are served in order, and the last one repeats;
  - `mock.strict` fails on unmatched outbound requests and names the closest stub;
  - verification runs after the final retry and joins the single failure list.
- **Fit:**
  - `HttpMockServer` gets one GUID per mapping, WireMock scenarios, and log entries counted by mapping GUID;
  - `responses:` has to reach three places that only know `response` today: `HttpMockServer.cs:38`, `TestCaseResolver.cs:19-24` and `VariableInjector.cs:46`.
- **Tests:**
  - U against a real WireMock.
  - C+AL:
    - the provider gets a 500 then a 200, and the test verifies 2 calls;
    - strict mode, with each of the three dependency calls verified once.
  - H for count and strict errors.
  - Integration doesn't apply, but must stay green after the provider change.
- **Defer if:** WireMock 2.8 scenarios turn out not to be deterministic.

**14. MOCK-002 Delays, faults and non-JSON stubs.**
- **AC:**
  - `delayMs`;
  - `fault: emptyResponse | malformedChunk`. WireMock.Net 2.8 has no connection reset; this is documented.
  - `bodyText` and `contentType` stubs; the JSON Content-Type is applied only when a stub sets none;
  - mock-only fields on `api.response` are rejected at hydration.
- **Deferred sub-item:** the WireMock templating flag. Templating collides with ConfIT's own `{{…}}` injection into mock bodies, and is recorded in the deferral log.
- **Tests:**
  - U.
  - C+AL:
    - a provider timeout (set in settings) gives the 504 envelope;
    - a fault gives 502;
    - a text stub gives 502;
    - a slow-then-fast sequence.
- **Defer if:** fault behaviour differs by platform.

## 5. Execution strategy

**5.1 Options compared**

| | A. Sequential, one session | B. Parallel worktrees, one agent per feature | C. Hybrid: foundations, then parallel tracks | **A′. Serial orchestration, fresh implementer per feature (recommended)** |
|---|---|---|---|---|
| Dependency order | natural | broken: 11 of 14 build on FIX-002/003 | tracks stay chained (007→008→009, 005→003, 006→MOCK-001) | natural |
| Merge conflicts | none | severe | high | none |
| Test environment | safe | fatal: fixed ports 5170/8887/8888/9999, and make targets kill processes by port | safe only when verification is serialised, which cancels the speed-up | safe |
| Design coherence | high | low | medium | high: checkpoints plus briefs carry the earlier contracts |
| Context limits | exhausted by about feature 5 | fine | fine | fresh context per feature; the orchestrator stays lean |
| Reviewability | self-review only | merging invalidates each review | mixed | an independent reviewer per commit |

Hot files:
- `BaseTest.cs` (9 features)
- `ResultMatcher.cs` (4)
- `Model/*` (8)
- `check-testcases.py` (about 11)
- CHANGELOG, `doc/`, `skills/` (every feature)
- `User.Api` and the csproj files

**5.2 Recommendation: A′.** It is the only option that keeps dependency order and one coherent pipeline design, and makes "green before commit" trustworthy, while every feature still gets a clean context and an independent review. Parallelism would save time on the cheapest part (writing code) and spend it again on conflicts and on suite re-runs that cannot share ports.

How it runs:
- **The worktree.** One reusable worktree at `../confit-impl` on branch `wip/impl`, outside the repo because `make clean` walks `.`. It is hard-reset to the branch tip before each feature, which also keeps build caches warm.
- **Agents.** A fresh Sonnet implementer per feature, a separate Sonnet reviewer, and the Sonnet `lattice:verifier`.
- **Integration.** Fast-forward merges only.
- **Overlap.** Only read-only work overlaps, such as drafting the next brief.

**5.3 Implementer brief** (`general-purpose`, `model: sonnet`, working in `../confit-impl` at `<tip-sha>`)

> **Inputs:**
> - `.lattice/insights/must-have-roadmap.md` §2, §3 and §4/`<ID>`;
> - the spec;
> - `.lattice/insights/architecture.md`;
> - the context docs and deferrals of the features this one depends on;
> - CLAUDE.md (refreshed in C0).
>
> **Goal:** the ACs for `<ID>`, as exactly one commit on `<tip-sha>`. Confirm with `git log -1` first.
>
> **Constraints:**
> - Keep BaseTest's constructors and protected virtuals, `MatchResponseBody`/`MatchResult`, 3-column rows and TestHttpClient's API. Add overloads only.
> - Build for net9 and net10. Use make targets only, from the worktree root, never from `src/`.
> - Examples: block-style YAML in both suites, or a stated reason why one doesn't apply. No new example test classes.
> - Never edit an existing expectation, unless the plan requires it; list any you do edit.
> - No new packages without a reason.
> - Follow the `#region` and `Method_Condition_ExpectedOutcome` (Given/When/Then) conventions.
> - Don't push. Never ask the user.
>
> **Lattice:** the flow and design level for `<ID>` (§3.7). Record decisions in the context doc. At a checkpoint, stop after Level 4 and report the design summary.
>
> **Done means:**
> - every AC maps to a test, with red-before/green-after evidence;
> - `bash .lattice/scripts/run-verification.sh .lattice/verification.yaml` is green, with summary.json attached;
> - a clean tree and exactly one commit, `type(scope): summary [<ID>]`, with the session's trailer;
> - docs, skills, tools, CHANGELOG and CLAUDE.md updated;
> - spec and context doc complete.
>
> **Stop without committing**, and draft the deferral entry (challenge, options, shortcut taken or avoided, question for the user), if:
> - an AC would break a constraint;
> - two designs remain that users would experience differently;
> - a test would have to be weakened;
> - verification fails twice.
>
> **Report (≤ 25 lines):** DONE, DEFER or BLOCKED · commit SHA · AC-to-test table · files by area · API/DSL changes · compatibility notes · stage times and per-suite test counts · open questions · learning candidates.

**5.4 Orchestrator procedure per feature**
1. Reset `../confit-impl` to the branch tip and spawn the implementer.
2. **Checkpoint features:** review the Level 4 design against this plan and the earlier contracts. Reply "go" or "defer" (SendMessage). Log the approval.
3. **On DONE, audit:**
   - exactly one commit;
   - the footprint matches the plan;
   - no weakened tests (no removed facts, edited expectations, new ignore or subset on old cases, or Skip);
   - public API changes are justified;
   - red-to-green evidence is present.
4. **Review.** The reviewer runs `lattice:review` on the commit and writes the review-log entry. Critical and high findings go back to the same implementer to amend. At most two rounds; then defer.
5. **Verify.** Run the verifier with `cd ../confit-impl && bash .lattice/scripts/run-verification.sh .lattice/verification.yaml`. The runner never changes directory itself. Check the per-suite counts against the ledger; they may only grow.
6. **Merge.** Fast-forward-merge into `feat/must-have-roadmap` and update the ledger.
7. **On a deferral:** record the entry, reset the worktree, and mark dependents blocked or re-scope them.

**5.4a Cost and resumability.**
- Expect roughly 14 implementer runs, 14 reviewer runs, at least 14 verifier runs, and up to 8 checkpoints: several hours, all on Sonnet.
- State survives in git (commits), the context docs and the deferral log. The ledger can be rebuilt from them.
- After an interruption, the run resumes at the first must-have that has no merged commit. Half-done work in the worktree is reset and redone, never patched.

**5.5 How you review the results**
- The final report.
- `git show <sha>` for each feature, read alongside its context doc (decisions log) and spec.
- `.lattice/reviews/review-log.md`.
- The deferral log.
- The batched learning candidates, which you approve before anything enters `operational-learnings.md`.
- A final full run on the branch tip.

## 6. Verification gate and commits

`.lattice/verification.yaml` runs these stages in order and stops at the first failure:

| Stage | Command | Added by |
|---|---|---|
| build | `make build` | C0 |
| unit | `make unit` | C0 |
| component | `make component` | C0 |
| component.applauncher | `make component.applauncher` | C0 |
| skills | `make skills` | C0 |
| integration | `make integration` | C0; the rerun pass joins in FLOW-005 |
| pack | `make pack.check` | TOOL-008 |

- **Runner.** Vendored from Lattice 2.2.0 to `.lattice/scripts/run-verification.sh`, with `runsDir: tmp/verification`.
- **failureHint.** Free the ports with `make services-stop`. Run from the repo root.
- **Time cap.** If step 0 takes more than about 8 minutes, split the stages into two configs that together still make up the full suite.

**Commits on `feat/must-have-roadmap`:**
- **C0** `chore(lattice): verification gate, must-have specs and run policy`. It contains:
  - the verification config and vendored runner;
  - `tmp/` added to `.gitignore`;
  - all 11 feature specs;
  - this plan, plus the competitive analysis, under `.lattice/insights/`;
  - a CLAUDE.md refresh (example TFMs, WireMock 2.8.0, `TEST_TAGS`, pipeline order);
  - the run policy below.
- **C1–C14** one per must-have, in table order. For example:
  - `fix(http): send api.request.params as the query string [FIX-001]`
  - `fix(deps)!: drop FluentAssertions; report every verification failure [FIX-003]`
  - `feat(mock): call verification, ordered responses, strict mode [MOCK-001]`
- **C15** `chore(lattice): close the must-have run`. It removes the run policy and keeps the verification gate. It also records deferral statuses and the epics' Deferred Items.

Run policy (`.lattice/config.yaml`, removed in C15):

```yaml
additional_instructions:
  requirement_forge: "Must-have run (.lattice/insights/must-have-roadmap.md): Autonomous mode; the roadmap §4 ACs are the intake and stand in for the review. Skip Step 6 (no epics/index regeneration)."
  design_blueprint: "Must-have run: the approved roadmap plus the orchestrator's checkpoint reply stand in for the user at every gate. Use .lattice/insights/architecture.md 'Recommended Direction' as the architecture rules. A judgment the roadmap does not settle, or any public API/DSL/compatibility call outside it: stop and defer."
  code_forge: "Must-have run: the roadmap section is the approved plan; Full autonomy. A significant deviation: defer instead of asking."
  bug_fix: "Must-have run: persistence on; proceed without waiting."
  refactor_safely: "Must-have run: the FIX-003 section is the approved refactor plan; proceed without waiting."
  review: "Must-have run: write the review-log entry."
```

Every line also says: "report learning candidates; never write operational-learnings.md during this run". learning-harvest requires your explicit approval for every entry.

## 7. Top risks

1. **`BaseTest.RunTest` is the hotspot** (9 features). Mitigations:
   - FIX-003's verifier is the single seam;
   - H grows with every feature;
   - checkpoints hold the design;
   - the reviewer checks `RunTest` stays a coordinator.
2. **Silent compatibility breaks:**
   - the transitive FluentAssertions reference is gone;
   - headers are enforced;
   - params are sent;
   - new built-in names;
   - `teardown` is a reserved key.

   Every commit carries Breaking/Changed CHANGELOG notes. The version (minor or 4.0) is your call.
3. **Environment and flakiness.** Local builds use SDK 11 and CI uses 10; the ports are fixed; there are cold starts. Mitigations: strictly serial work, count-based endpoints, and intervals of 200 ms or less. With your permission to push, a CI run on the branch at the end.
4. **Autonomy weakens Lattice's gates.** Mitigations: specs written up front, design checkpoints, a separate reviewer, every approval logged, and learnings held for you.
5. **Sonnet on the hardest designs** (FLOW-003 hooks, ASSERT-007 alignment, ASSERT-009 XML, MOCK-001). Mitigations: fixed ACs and triggers, checkpoints, and deferral made cheaper than improvising. Expect more deferrals among the high-risk items.
6. **Budgets.** Mitigations: compact reports, the verifier's split-config fallback, and resumable state (§5.4a).

## 8. Final report and end-to-end check

After C15, one full `lattice:verifier` run on the branch tip. The report then covers:
- completed must-haves with commit SHAs;
- skipped or compromised ones and why (for example the templating sub-item, and the suite hooks if they fall back);
- test evidence per feature (counts plus the verification headline);
- review findings resolved;
- the architectural questions waiting on you;
- learning candidates for your approval.

Follow-ups, out of scope:
- `TestHttpClient` drops content headers (GraphQL's Content-Type);
- the checker accepts a scalar `depends`;
- `src/global.json` (10.0.100) can't resolve the local SDKs, and the release job packs from `src/`;
- epic and index hygiene;
- the release version decision.
