# Decisions for review

Calls made during the must-have run while the user was away, with the reasoning, the options considered and what was picked, so they can be reviewed or overturned later. Newest last. Each entry says how to undo it. Anything that was skipped is in `deferred-must-haves.md` (created only if something is deferred).

Standing rules the run follows: nothing is pushed; no release or version is decided here (the CHANGELOG records changes under Unreleased); a test is never weakened to pass; `operational-learnings.md` is not written without approval.

## How to read an entry

**Decision** — what was chosen. **Options** — what else was on the table. **Why** — the deciding reason. **Review if** — what would make you want to overturn it. **Undo** — where and how.

---

## Run order

**Decision:** FIX-003, then TOOL-008, ASSERT-006, ASSERT-010, ASSERT-007, ASSERT-008, ASSERT-009, FLOW-003, FLOW-006, MOCK-001, MOCK-002, then a closing commit.
**Options:** the roadmap's wave order (TOOL-008 in wave 1, before ASSERT-*); the user's list, which omitted TOOL-008.
**Why:** the user asked for TOOL-008 right after FIX-003 (reply at the FIX-003 design checkpoint). Everything else is the user's order.
**Review if:** you want a different order — it only matters for the dependencies in each spec's `depends_on`.
**Undo:** n/a.

## FIX-003 (approved by the user at the design checkpoint)

These four were put to the user and approved; they are recorded so the later features can be read against them.

1. An absent semantic field becomes a failure in `MatchResponseBody`, editing one test (`ResultMatcherTests…ThrowsNamingTheAbsentField`). `SemanticMatcher.Apply` keeps its old contract.
2. `make pack.check` and the `pack` gate stage are added by FIX-003, not TOOL-008.
3. The release version is the user's, later. The breaking changes (transitive FluentAssertions reference gone; the exception type changed) are listed in the CHANGELOG under Unreleased.
4. No internal `VerificationFailure` type; failures are strings until a feature needs a kind.

## Known flaky unit test (gate policy)

**Decision:** when `HttpReadinessProbeTests.TryProbe_ServerReturns500_ReturnsFalse` fails once, the run reruns the unit stage and proceeds if it passes; the flake is reported, not fixed in this run.
**Options:** fix `TestPort.GetFree()` (it hands out a port that another test host can take before it is bound) now; rerun-and-report; skip the test.
**Why:** it is pre-existing and unrelated to every feature here, the fix touches test infrastructure shared by many tests, and skipping a test is a weakening. It failed twice in the whole run (net9.0 earlier, net10.0 during FIX-003), and passed on rerun both times.
**Review if:** the gate fails on it more often. A fix is a small change in `test/ConfIT.UnitTest` (hold the listener until the server starts, or retry on `Address already in use`).
**Undo:** n/a.

## FIX-003 implementation notes worth a look

- `SemanticMatcher.Apply` (public) keeps its contract by delegating to the new internal `Evaluate`; one edge differs (an unknown matcher name in a later spec now throws even after an earlier spec failed). The pipeline validates names first, so only a direct caller could notice. Logged in the context doc.
- The pack check prints the existing NuGet audit warnings (NU1902) from WireMock's transitive packages. They are real and pre-existing, so they are not hidden.

## TOOL-008 (package test-file copy)

**Decision:** the targets set `CopyToOutputDirectory=PreserveNewest` only on items that have none; explicit `<None Update>` entries keep their own value (`Always` in the examples).
**Options:** `Always` for everything (matches the examples, rewrites files every build); overwrite explicit entries.
**Why:** an explicit entry is an author's choice and must win; `PreserveNewest` is the SDK's normal incremental behaviour.
**Review if:** you would rather the package copy with `Always`, as the docs have always shown.
**Undo:** one word in `src/ConfIT/build/ConfIT.targets`.

**Decision:** the automatic copy relies on the SDK's default item globs; a project with `EnableDefaultItems` or `EnableDefaultNoneItems` off keeps listing files explicitly (documented).
**Options:** `Include` the files when the defaults are off (brings back the duplicate-item error risk).
**Why:** rare in test projects, and the safe `Update` approach cannot create duplicates.
**Review if:** you know of consumers who turn default items off.
**Undo:** n/a.

**Decision:** `suite.config.yaml` is copied by default whatever `ConfITTestFolders` says; only `ConfITCopyTestFiles=false` stops it.
**Options:** treat it as part of the default folder (a folder list would drop the config file).
**Why:** the folder list is about test-file folders; the config file lives at the project root.
**Review if:** you want one switch to control it.
**Undo:** `src/ConfIT/build/ConfIT.targets`.

**Decision:** the pack check restores the fixture from the packed package only (no nuget.org) and checks one SDK per run (`PACK_CHECK_SDK` pins one); I ran both the local SDK and the CI one before committing.
**Options:** also restore from nuget.org; loop over every installed SDK.
**Why:** the verdict must not depend on the network or on which SDKs a machine has. ConfIT's own dependencies are already cached by the build that precedes the pack.
**Review if:** the check fails on a clean machine with an empty NuGet cache (run `make build` first).
**Undo:** `tools/pack-check.sh`.

## ASSERT-006 (response header assertions)

**Decision:** failures are reported in the order status → headers → body.
**Options:** headers after the body; headers before the status.
**Why:** header failures are one line each and describe the response envelope; a body diff can be long, so headers placed before it stay visible.
**Review if:** you prefer the body first, as the spec's scenario order implies.
**Undo:** the order of two calls in `src/ConfIT/Matching/ResponseVerifier.cs`.

**Decision:** `Content-Type` media types compare case-insensitively; every other header value compares exactly (ordinal), as the spec says.
**Options:** exact for `Content-Type` too.
**Why:** media types are case-insensitive by definition, so `Application/JSON` is a correct response.
**Review if:** you want strictly exact comparison everywhere.
**Undo:** one comparer in `src/ConfIT/Matching/HeaderVerifier.cs`.

**Decision:** the roadmap's "response document" (RD) is not built here; ASSERT-006 adds an internal `ResponseHeaders` view that RD's `headers` member can be built from.
**Options:** extract RD from `VariableExtractor` now.
**Why:** RD's only consumer so far would be `extract`, which would change for no ASSERT-006 behaviour; ASSERT-008 (assertion expressions) is where RD pays off.
**Review if:** you expected RD to land with this feature.
**Undo:** n/a — ASSERT-008 will introduce RD.

**Decision:** the example service's `POST /api/user` now returns `Created` with a `Location` header (status and body unchanged), so the examples can assert a real header and then `GET` it.
**Options:** a new endpoint just for headers.
**Why:** the roadmap plans this additive change; no existing example expectation changes.
**Review if:** you do not want example-service changes.
**Undo:** `example/User.Api/Controller/UserController.cs` (and the new example files).

## ASSERT-010 (failures that show the request)

**Decision:** secrets are masked when a header is recorded into the exchange, not when the block is rendered.
**Options:** mask at render time.
**Why:** no later output path (a future report, a new log line) can then print a secret by forgetting to mask it.
**Review if:** you want the raw values available to a future feature (for example a HAR export); that would need an explicit, opt-in unmasked capture.
**Undo:** `src/ConfIT/Runner/Http/HttpExchange.cs`.

**Decision:** the request block goes to the console buffer only, not into the exception message.
**Options:** append it to `ConfITAssertionException`'s message.
**Why:** the spec fixes the console channel and an unchanged exception; a multi-line request in every message would also duplicate it in xUnit's failure report.
**Review if:** your CI shows only the exception message and not test console output.
**Undo:** n/a — a follow-up could add an opt-in.

**Decision:** `dotnet test` with the repository's default logger verbosity (`minimal`) hides a test's console output, including the new block; read failures with `TEST_OPTS='--logger "console;verbosity=detailed"' make component`. The docs now say it.
**Options:** change the Makefile default to `detailed` (very noisy on green runs).
**Why:** not changing CI output for passing runs.
**Review if:** you want the default to change.
**Undo:** n/a.

## ASSERT-007 (subset matching and unordered arrays)

**Decision:** array elements under `arrayOrder: any` are paired by an exact bipartite matching first, then leftovers by shared values (only above zero), and elements with no partner are reported on their own and removed from the comparison.
**Options:** JsonDiffPatch's object-hash array matching; pairing leftovers by position.
**Why:** the spec's defer trigger was "failure output cannot stay field-level under any-order matching"; the object-hash option reports whole-element add/remove, and first-fit pairing gives wrong answers under subset.
**Review if:** a large-array suite is slow (matching is quadratic per nesting level; the spec assumed tens to a few hundred elements).
**Undo:** `src/ConfIT/Matching/BodyAligner.cs`; the settings stay.

**Decision:** an expected `{}` under `subset` matches any object (documented).
**Options:** special-case an empty expectation as "empty object".
**Why:** it is the direct consequence of "extra fields are ignored", and authors wanting an empty object keep `strict`.
**Review if:** you would rather forbid `body: {}` in subset mode.

**Decision:** moved elements in the default (ordered) comparison are detected from the bodies on the failure path (`an element moved: response position N, expected position M`); `DeltaFormatter` is unchanged.
**Options:** teach `DeltaFormatter` to render moves (the plan's wording).
**Why:** JsonDiffPatch never emits a move operation for these arrays, so the formatter has nothing to render.
**Review if:** you want moves detected even when the diff passes (it never does: equal arrays pass).
**Undo:** `BodyAligner.DetectMoves` and its call in `ResultMatcher`.

**Decision:** a test-level invalid `matcher.mode` / `arrayOrder` fails the whole file when `TestReader` loads it (as a bad `depends` does), as the spec says.
**Options:** fail only the test that sets it.
**Why:** the spec says "loading fails"; `DependencyValidator` is the precedent.
**Review if:** a single typo failing every test of a file is too harsh for your suites.
**Undo:** the `MatcherSettingsValidator.Validate` call in `src/ConfIT/Reader/TestReader.cs` (execution-time validation remains).

## ASSERT-008 (assertion expressions and more matchers)

**Decision:** an assertion entry is `{ path, each?, <operator>: <operand>... }` with operators as sibling keys; `exists` takes `true`/`false`; `each: true` is a flag. Resolves the spec's open question on the YAML spelling.
**Options:** operators nested under an `operators:` key; `each` as an operator.
**Why:** it reads as "this path, these checks" and needs no extra nesting; `[JsonExtensionData]` captures the operators so the model carries no property per operator.
**Review if:** you prefer the nested form; it changes only the model and the checker.
**Undo:** `src/ConfIT/Model/AssertRule.cs`, `tools/check-testcases.py`.

**Decision:** a body value an assertion judges leaves the exact comparison on both sides ("claiming"), for `$.body...` paths that select object properties; array elements selected directly and the bare `$.body` claim nothing.
**Options:** claim nothing and require `ignore` as well (the spec rules this out); remove array elements (shifts later positions).
**Why:** the spec's claiming rule; removing array elements would break position-based comparison of the rest.
**Review if:** you want `$.body.items[0]` claimed too (it would need element placeholders).
**Undo:** `ClaimAssertedValues` in `src/ConfIT/Matching/ResultMatcher.cs`.

**Decision:** `oneOf(a,b)` compares the value's text; `in` compares JSON type and value.
**Options:** typed `oneOf`.
**Why:** a semantic-matcher parameter is text; `in` has typed YAML operands.
**Review if:** you need `oneOf(1,2)` to reject the text `"1"`.

**Decision:** date-like JSON strings arrive as dates (Newtonsoft default), so text operators fail on them; documented, and `isIsoDateTime`/`pattern` remain the tools.
**Options:** re-read response bodies without date parsing (touches `ResponseBodyReader` for everything).
**Why:** out of scope and risky for the other features.
**Review if:** assertions on timestamps matter to your suites.
**Undo:** n/a.

## ASSERT-009 (non-JSON response bodies)

**Decision:** an omitted `body` on a text or XML response is "not compared exactly" only when the test also states the text (`bodyText`, `matcher.assert` or `matcher.semantic`); a test that states nothing keeps FIX-002's "expected an empty body". **Narrower than the spec's literal wording.**
**Options:** the literal reading (an omitted body on text/XML is never compared, so a test that states nothing passes against any text); editing the FIX-002 test for it.
**Why:** the literal reading would let a 200 response carrying an HTML error page pass a test that asserts nothing about it, a silent weakening of FIX-002. Every spec scenario states something, so all hold.
**Review if:** you want the literal behaviour (vacuous pass).
**Undo:** the `textIsStated` parameter in `src/ConfIT/Matching/BodyPresence.cs` / `ResultMatcher.cs`.

**Decision:** three existing tests were edited because the spec reverses their expectation: `ResponseBodyReaderTests` (a `text/html` or `text/plain` body is `Text`, not `NotJson`; two tests) and `EmptyBodyPipelineTests.Execute_TextResponseAndJsonStringExpected` (now `…_Passes`: text `OK` against `body: OK` passes, spec scenario 1). Nothing else was changed to pass.
**Options:** keep them as they were (they would contradict the spec's acceptance criteria).
**Why:** they pinned FIX-002's provisional rule "any non-JSON body is an error", which ASSERT-009 replaces. Their protective intent (a body that contradicts its label fails clearly) is covered by new tests.
**Review if:** you disagree that a text body equal to an expected JSON string should pass.

**Decision:** `ResponseBodyKind.NotJson` stays and now means "contradicts its declared JSON or XML type"; unknown or missing types fall back to JSON-if-it-parses-else-text.
**Options:** rename it (touches ten unrelated tests).
**Why:** its tests describe exactly that meaning; the new kinds sit beside it.

**Decision:** XML leaves are always strings and a single element is an object while a repeated element is an array (Newtonsoft's rule, documented); DOCTYPEs are rejected.
**Options:** infer numbers and booleans; force arrays by schema; XPath (the spec's "ask if untrustworthy").
**Why:** one documented rule, no guessing; assertions on a collection that may have one element should use `count` on a path known to repeat.
**Review if:** single-versus-repeated is too surprising for your XML services (then XPath is the next step).

## FLOW-003 (always-run teardown and suite hooks)

**Decision:** `teardown:` is a mapping of step name -> step (like the file's tests), not the spec's "list of steps"; it is a reserved top-level key, and a test named `teardown` is rejected at load, naming the file.
**Options:** a list of anonymous steps; a different key that cannot collide (`$teardown`).
**Why:** a step needs a name for its result row, its `depends` and its variables, so a mapping reuses the whole test DSL and every existing validator. A list would need a second naming scheme.
**Review if:** you would rather keep `teardown` available as a test name and reserve a `$`-prefixed key (a bigger break for new files, none for old ones).

**Decision:** hooks run once per bootstrapped suite, which is once per fixture instance (per `IClassFixture` test class).
**Options:** a process-wide guard so setup runs once per run; documenting it.
**Why:** a process-wide guard would run teardown at an unknowable moment (xUnit has no "last class finished" signal without a collection fixture) and hide a real xUnit property. The examples have one class per suite; the docs say to share a collection fixture otherwise.
**Review if:** your suites have several test classes and you want a once-per-process guarantee; that needs a library-owned singleton and a process-exit teardown.

**Decision:** a failed setup stops the suite and does not run the teardown hook; a failed teardown-hook step is a failed row and never throws.
**Options:** run teardown after a failed setup; throw from `Dispose`.
**Why:** teardown would try to remove data setup never finished creating, and an exception from `Dispose` would mask the test results and leave infrastructure running.

**Decision:** hook steps run on a thread-pool thread, awaited synchronously, and the runner is disposed straight away.
**Options:** run on the fixture constructor's thread; keep one runner for setup and teardown.
**Why:** a fixture constructor runs under xUnit's synchronization context, where awaiting the pipeline deadlocks (proved red/green with an asynchronous stub); a long-lived runner would hold the mock server's port against the first test class.

**Decision:** manual wiring (a suite built without `SuiteBootstrapper`) gets file-level `teardown:` but no hooks.
**Options:** a public step-runner API.
**Why:** it would commit the library to a public surface for a use that has a documented alternative (a `BaseTest` subclass in the fixture).
**Review if:** consumers who wire suites by hand need hooks.

## FLOW-006 (retry, poll-until, delay and timeout)

**Decision:** in a retried test that passes before its last attempt, `ITestProcessor.After` runs after the verification that passed it; the last attempt, and every test without `retry`, keep `Log`, `After`, then `Verify`.
**Options:** call `After` for every attempt (the spec says once); verify a clone and then re-verify the real body after `After` (double work, and the loop still cannot know an attempt is final before verifying it).
**Why:** the loop only learns an attempt was the last one by verifying it. The one casualty is a processor that edits the actual body in `After` to change the outcome; it still can on the last attempt and in every non-retried test. Documented in the CHANGELOG and `test-file-format.md`.
**Review if:** you have processors that depend on editing the body in `After` and also want retry.

**Decision:** `timeoutMs` must be at least 1; the spec only rejects negative values.
**Options:** treat 0 as "no limit"; allow 0 (cancels every request before it is sent).
**Why:** a 0 that means something different from every other number is a trap, and a 0 that fails every request is a typo. Naming the key and the minimum is the clearer error.

**Decision:** an unsupported HTTP method now fails before mock setup and `ITestProcessor.Before` (it was raised inside the request); `NotSupportedException` and its message are unchanged.
**Options:** leave it in `Execute`, where retry would repeat it N times before reporting it.
**Why:** it is decidable from the definition alone, which the spec says is never retried.

**Decision:** any exception from the send, the read or `Verify` on a non-final attempt is retried, including whatever a consumer's overridden `Verify` throws; nothing is retried that the definition alone decides.
**Options:** an allow-list of exception types (an overridden `Verify` with xUnit's own assertions would never retry).
**Why:** `Verify` is a protected virtual precisely so consumers can plug their own assertions in.

**Decision:** `delayAfterMs` is awaited in `RunTest`'s `finally`, after the result is recorded and the console is flushed, so it is not part of the reported duration; it applies to passed and failed tests, never to skipped tests or tests whose settings were rejected. Hook steps (FLOW-003) get retry, timeouts and delays too, through the same pipeline.
**Options:** await before recording (inflates the duration); apply to every outcome.

**Decision:** values are plain integers; no `{{variable}}` is injected into them, and there is no suite-wide default retry.
**Options:** accept numeric strings (a second parse path); suite default (out of scope in the spec).
**Review if:** you want `attempts: "{{retries}}"` or a per-environment default (QA slower than local).

**Decision:** the unit-test stub (`StubHandler`) now stops waiting when the request is cancelled, like a real handler; no other test changed.
**Why:** otherwise a timeout test would wait out the stub's delay instead of the limit under test.

## MOCK-001 (call verification, sequenced responses, strict mocks)

**Decision:** sequenced responses use a library-owned `SequencedResponseProvider` (one mapping, one guid, an atomic counter), not WireMock scenarios.
**Options:** `InScenario` / `WhenStateIs` / `WillSetStateTo` with one mapping per entry (what the roadmap named); `WithCallback` (a hand-built response message).
**Why:** scenarios mean N mappings and N guids per interaction and shared named state, which is exactly the determinism risk the roadmap flagged as a reason to defer. A counter in the provider is deterministic by construction, resets with the server per test, and keeps counting and strict mode to one guid per interaction. The DSL is unchanged by this choice.
**Review if:** you would rather have WireMock's own scenario state visible in its admin API or logs while debugging.

**Decision:** the YAML spelling (the spec's open question): `verify: { count | min and/or max, body, headers }`, `responses:`, `mock.strict`. `count` excludes `min`/`max`; `verify` needs one of them; `verify` needs a response to count calls to.
**Options:** `times` / `atLeast` / `atMost`; a separate `expect:` block.
**Why:** the spec's proposal, one key per meaning; a `verify: {}` that checks nothing would be an inert field.

**Decision:** mock verification runs once after the attempt loop and merges after the response failures into one `ConfITAssertionException`; a non-assertion exception from the loop (transport error, timeout, a consumer's own `Verify`) propagates unchanged and gets no mock failures.
**Options:** verify inside each attempt (a retry could satisfy a `verify` count); always wrap (disguises the exception type).
**Why:** the spec says after the last attempt, and the single-verdict rule of FIX-003 is about assertion failures.

**Decision:** `VerifyAsync` re-reads a failing result for up to 300 ms before believing it.
**Options:** read once (a rare false failure when the service returns before the server has logged its last call); wait always (slows every passing test).
**Why:** WireMock logs a request just after writing the response. A passing test never waits; a failing one pays 300 ms. The window is also why an extra late call after a passing check cannot be caught.
**Review if:** 300 ms per failing mock check is too much or too little for your CI.

**Decision:** `strict` with no interactions still rejects every outbound call ("no stubs are registered"); an interaction with neither `response` nor `responses` and no `verify` is still skipped silently, as before.
**Options:** treat a stub-less strict mock as off; make a response-less interaction an error.
**Why:** the first is the only way an empty strict mock means anything; the second would be a breaking change outside this feature.

**Decision:** the example provider (`JustAnotherServiceProvider`) now tries a dependency call a second time on a 5xx, with a fresh request each time. The integration suite is unaffected (the real dependency does not fail); all existing component tests pass unchanged.
**Why:** the spec requires it so the examples can prove a 500-then-200 sequence; the red proof (provider without the retry makes `CreateUser_DependencyFailsOnce` fail) is recorded in the context doc.

## MOCK-002 (delays, faults and non-JSON stubs)

**Decision:** `fault` is implemented by ConfIT's own provider (it aborts the connection through the `HttpContext`), not by WireMock.Net's built-in `FaultType`.
**Options:** use `FaultType.EMPTY_RESPONSE` / `MALFORMED_RESPONSE_CHUNK`; defer faults (the spec's trigger is "fault behaviour differs by platform").
**Why:** probed against the real 2.8.0 engine before designing: the built-in faults answer a normal `200` with an empty body (or garbage bytes) and never drop the connection, so a service handles them as responses and the spec's acceptance criteria ("the call fails at the connection level") could not hold. The roadmap's premise about the engine was wrong. Aborting the connection is the web server's behaviour, so it does not vary by OS (checked on macOS only; Linux CI will confirm). No connection-reset is offered, as the spec said.
**Review if:** you would rather keep the engine's own fault types and accept the weaker behaviour, or you want a true RST fault.

**Decision:** the mock-only-field check on `api.response` (`delayMs`, `fault`, `contentType`) runs when the test starts, not when the file loads.
**Options:** a `TestReader` validator (the spec's "when the test file is hydrated" read as load time).
**Why:** a bad definition then fails its own test, not every test of the class, and hand-wired suites get it too; consistent with FLOW-006's settings. It still fails before any request.

**Decision:** the example provider's timeout in the component-test settings is 1000 ms, and the slow stub uses `delayMs: 1500`; the spec said 200 ms.
**Options:** 200 ms.
**Why:** every existing component test runs under this setting and a cold first outbound call can take several hundred milliseconds; 200 ms would be a flake risk across the whole suite for no extra coverage.

**Decision:** a stub's own `Content-Type` in `headers` is now honoured; the JSON default applies only when neither `contentType` nor that header sets one. Setting both is an error. A `bodyText` stub with no `contentType` is served as `application/json` (the spec's literal rule).
**Options:** leave the overwrite (a custom header silently lost); default `bodyText` to `text/plain`.
**Why:** the spec requires the first; the second would be a rule the spec did not state. Existing JSON stubs are unchanged.
**Review if:** you want `bodyText` to default to `text/plain`.

**Decision:** the example provider retries once on a 5xx **or a dropped connection**, never on a timeout or an unparsable answer, and an empty body still deserializes to `null` as before.
**Why:** lets one example show "drops once, then recovers" and another "keeps dropping: 502"; retrying a timeout would double the wait; leaving the empty-body path alone keeps the existing behaviour for an unmatched mock.

**Decision:** WireMock response templating stays deferred (see `.lattice/insights/deferred-must-haves.md`).
**Why:** its `{{ }}` collides with ConfIT's own variable injection into mock bodies.

## Unit-test audit (after the 14 features)

**Decision:** a Sonnet agent audited the unit suite for redundancy on its own branch; I re-measured coverage line by line on both branches and merged only after the full gate passed. Result: 13 cases removed (951 to 938 per framework), line and branch coverage identical (2283 of 2476 lines, 620 branch lines unchanged). The agent's report, with every removal, the borderline tests it kept and the gaps, is `.lattice/insights/unit-test-audit.md`.
**Review if:** you think any of the 13 should come back; each is its own revertable commit (`git revert <sha>`, messages `test(audit): drop ...`).

**Finding that matters more than the removals:** a mutation of `ResultMatcher.IsParentMatching` (always true) leaves all 938 tests green, which I reproduced. The path-scoped `ignore` / `pattern` rule (`a__b` ignores `b` only under `a`) has no test that can fail for it, and two tests named for it (`PathScoped_OnlyRemovesMatchingField`, `NonWildcardIgnoreWithArraySibling`) cannot fail for what their names claim. Not fixed here: adding tests was outside the audit's remit.

**Flaky tests found and fixed (test-side only):** the malformed-chunk fault test (mine, MOCK-002: the abort can reset the connection before the headers are read, about 14% under load), a FLOW-006 diagnostics test (mine: asserted the output lacks "503", which random digits in a test name or a duration can contain, about 1 run in 50), and the readiness-probe tests (cleanup threw "Address already in use" when closing a listener while the other target framework's host held the port). 60 consecutive `make unit`-style runs are clean (2 of 40 failed before). The fault docs now say what the client really sees (a reset or a premature end, whichever reaches it first).

## Update: the readiness-probe flake is fixed (supersedes "Known flaky unit test")

`HttpReadinessProbeTests.TryProbe_ServerReturns500_ReturnsFalse` failed on four gate runs (net9.0 and net10.0 hosts picking the same "free" port between `GetFree()` and the bind). Rather than keep rerunning it, `TestPort.StartHttpListener()` now retries on a lost bind with another port (up to 10 attempts); the two HttpListener probe tests use it. Nothing is skipped or weakened; the tests assert exactly what they did.
**Review if:** you would rather keep the helper out of the test project; it is test-only (`test/ConfIT.UnitTest/Server/Http/AppLauncherTests.cs`).

## Maintainer skills and the capability manifest (2026-11-24, made while you were away)

You asked for the skills to be designed so they stay correct without much upkeep. These are the calls I made; each is reversible.

**Decision:** keep **three** maintainer skills (`confit-docs`, `confit-examples`, `confit-feature`) and give them one shared source of truth, `tools/capabilities.yaml`, instead of letting each skill grep the code. It lists only what the code cannot say: a syntax, a behaviour, a key too common to search for, a way of configuring something. Names that exist in `src/` are found by the scan and need no entry.
**Why:** the audits kept finding gaps in exactly the promises that have no name (nested `a__b` paths, `verify: { min, max }`, a suite-level default matcher, `api-key` auth). A scan cannot find those; a short curated list, checked in both directions, can. Listing all 139 capabilities by hand would have recreated the rot the docs had.
**Review if:** you would rather have the full list written out; `make capabilities` prints it on demand.

**Decision:** evidence is a **marker** (a pattern that must appear in the executable text of a test, or in `suite.config.yaml`), not a test name and not a tag.
**Why:** renaming or deleting an example cannot leave a stale link, no example file needs editing, and a name that appears only in a comment no longer counts. That last rule alone exposed `lte`, `isIsoDate` and `enableLogs`, which had been "demonstrated" by comments.
**Review if:** a marker proves too loose; it shows the syntax is used, not that the test fails when the feature breaks (the red proof does that).

**Decision:** I approved route `GET api/examples/6` (fixed data, additive) for the `isIsoDate` example, and built the other missing examples: `lte` and `verify: { min, max }` in the suites that needed them, a suite-level default matcher in the **AppLauncher** suite (`component: matcher: arrayOrder: any`, shown by `06-suite-default-matcher.yaml`), and component twins of the two integration-only files (`19-array-responses`, `20-nested-structures`).
**Why:** each closed a gap the new check reported, each has a red proof (broken on purpose, the right test failed, restored), and the gate is green.
**Review if:** you do not want the suite default in the AppLauncher suite (no other test there uses arrays, so nothing weakened); remove the `matcher:` block and its example, and the manifest entry goes back to `pending`.

**Left pending on purpose** (each has its reason in the manifest, and none fails a run): `verify.headers` and `mock.request-headers` (the sample service sends no header a stub could match: give `JustAnotherServiceProvider` a fixed request header), `auth.bearer` and `auth.api-key` (no passing example; the qa environment is never run), `auth.scope` (the token stub in `TestSuiteFixture.cs` ignores the request), `startup.readiness-http`.
**Why not built:** each needs a change to existing service code or a C# fixture, outside what an example may do, and I did not want to touch the sample service's existing behaviour unasked.

**Decision:** `check-docs.py` no longer reports "name not demonstrated in any example"; `example-coverage.py` owns that. `check-docs.py` gained a `manifest` check (each entry's `doc` page must exist and say its `docmark`).
**Why:** two tools answering the same question will drift; one owns demonstration, the other owns explanation.

**Decision:** the testing tooling (`tools/test-health.py`, its tests, the `confit-test-health` skill) was removed from the repository, as you asked, and kept at `tmp/removed/` (git-ignored). A unit-test mutation I found with it (a path-agnostic `ignore`) stays fixed by the three tests added earlier.
**Review if:** you want the design back when Stryker.NET is integrated; the references describe the audit method.
