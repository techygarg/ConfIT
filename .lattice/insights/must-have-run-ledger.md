# Must-have run — final record

The 14 must-haves (all but TOOL-003, the CLI) were built on `feat/must-have-roadmap`, one commit each, after the verification gate and the run policy were set up in `ece3d6a`. This closing commit removes the run policy and keeps the gate. Nothing is pushed. Plan: [must-have-roadmap.md](./must-have-roadmap.md). What you need to review: [decisions-for-review.md](./decisions-for-review.md). What was not delivered: [deferred-must-haves.md](./deferred-must-haves.md). Review entries: `.lattice/reviews/review-log.md`.

## Baseline and result (test counts may only grow)

| | main @ 9280dd1 | branch tip |
|---|---|---|
| unit (each of net9.0 and net10.0) | 272 | 951 |
| component (in-process) | 20 | 64 |
| component, service as a real process (AppLauncher) | 7 | 15 |
| integration (and the `rerunnable` second pass) | 29 | 66 |
| verification gate | 6 stages | 7 stages (adds `make pack.check`) |

## Features, in commit order

| # | Feature | Commit | What | unit | component | AppLauncher | integration |
|---|---|---|---|---|---|---|---|
| 1 | FIX-001 | `8a45fd8` | send `api.request.params` | 306 | 26 | 7 | 35 |
| 2 | FIX-002 | `097ab30` | empty and bodyless responses; the pipeline harness | 374 | 30 | 7 | 39 |
| 3 | FLOW-005 | `2f8b5cc` | generated data and test `vars`; the `make integration` second pass | 450 | 33 | 7 | 42 |
| 4 | FIX-003 | `b4b5afe` | drop FluentAssertions; one exception lists every failure | 501 | 33 | 7 | 42 |
| 5 | TOOL-008 | `cb92ef2` | test files copied from the package; `make pack.check` | 501 | 33 | 7 | 42 |
| 6 | ASSERT-006 | `129fa6e` | response header assertions | 543 | 35 | 7 | 44 |
| 7 | ASSERT-010 | `7054975` | failures show the request | 580 | 35 | 7 | 44 |
| 8 | ASSERT-007 | `bbab1e9` | subset matching, unordered arrays | 631 | 40 | 7 | 49 |
| 9 | ASSERT-008 | `3c66a7d` | assertion expressions, five more matchers | 730 | 44 | 7 | 53 |
| 10 | ASSERT-009 | `c570fd1` | text and XML response bodies | 786 | 47 | 7 | 56 |
| 11 | FLOW-003 | `fad6d6d` | always-run teardown and suite hooks | 821 | 51 | 7 | 61 |
| 12 | FLOW-006 | `48f9b7d` | retry, poll-until, delays, per-request timeout | 869 | 56 | 7 | 66 |
| 13 | MOCK-001 | `6970c62` | call verification, sequenced responses, strict mocks | 921 | 59 | 10 | 66 |
| 14 | MOCK-002 | `8883e4d` | delays, faults, text and XML stubs | 951 | 64 | 15 | 66 |

Counts are those after each commit's full gate. Every feature has a spec in `.lattice/requirements/features/` and a design doc in `.lattice/context/` written before its code, and a review entry; the lattice skills ran per feature (design-blueprint and review for each; code-forge for FIX-003 and TOOL-008, then applied inline). After the first three features the run moved to one session with no sub-agents, at your request (cost).

## Learning candidates (proposals — `operational-learnings.md` was not written)

- Agent `isolation: worktree` creates the worktree from main's tip, not the dispatcher's branch: a brief that depends on unmerged commits needs a first step that fast-forwards to the run branch; the 'confirm base commit, stop if it differs' guard caught it before any work was done.
- Review-log entries (FIX-001 written, untracked .lattice/reviews/review-log.md): reviewers append to main checkout .lattice/reviews/review-log.md (untracked until C15).
- I run the gate script directly in the worktree instead of spawning the lattice:verifier agent (same deterministic script, fewer spawns) — mention in final report.
- (FIX-001) Make negative-case example assertions echo their inputs so dropping the feature turns the example RED; keep one end-to-end example per DSL field (inert-field recurrence: HttpTestRequest serves send+match roles); wire-format tests assert Uri.PathAndQuery and decode with an independent parser.
- (FIX-001/002) TestPort.GetFree() TOCTOU flake in HttpReadinessProbeTests (net9 and net10 test hosts run in parallel) — pre-existing, report as follow-up; the sandbox refuses compound shell commands mixing git/make with variable expansion (use plain commands and `git commit -F`).
- (FIX-002) JToken annotations carry out-of-band facts through JToken-only signatures (DeepClone drops them: read before cloning); JsonDiffPatch maps C# null to an empty-string token (normalise missing expectation to JValue.CreateNull()); 'nothing was written' tests need a passed-run guard + control sibling; HttpContent.ReadAsStringAsync throws on unsupported charset (reading 'never throws' needs a catch/fallback); when a DSL meaning changes, grep the lints (check-testcases.py) for the rule that encoded the old meaning.
- Adding a reference-type member (a list) to a public record changes its synthesized `==`: override `Equals`/`GetHashCode` over the identity members, and test it.
- Check each spec acceptance criterion against the code it would change before the design is approved: two of FIX-003's own criteria (an unmatched `pattern` must stay silent for wildcard-over-empty-array; a failing semantic field must leave the diff) contradicted existing behaviour and were only found by reading `ResultMatcher`.
- A python heredoc written with a normal triple-quoted string eats backslashes that a C# raw string needs; write test sources with `<<'EOF'` shell heredocs or raw python strings.
- The known flake `HttpReadinessProbeTests.TryProbe_ServerReturns500_ReturnsFalse` appeared again (net10.0 this time); a rerun passes.
- On macOS `mktemp -d` is under the `/var` symlink and MSBuild loses `%(RecursiveDir)` for globbed items there (every file copies flat): any script that builds a project in a temp dir must use the physical path (`pwd -P`).
- Prototype an MSBuild mechanism in a throwaway project before writing the design (Update vs Include, Content vs None, metadata-only-if-unset): it settled four open questions in minutes.
- A check that only ever passes is not a check: prove each assertion red by sabotage (drop an extension, pack without the targets) and record it.
- Keep the old parameters honoured when a protected virtual's body moves into a helper: `BaseTest.Verify(…, expectedResponseBody, …)` may be overridden to pass a different value to `base`, so the helper must read that argument, not the same data from another object.
- A feature that adds a check to an existing field (headers) cannot be proven by a passing example alone: a sabotaged expectation must turn the example red.
- Code-forge's per-component checks were applied inline from ASSERT-006 on; the skill was invoked for FIX-003 and TOOL-008 and the design-blueprint and review skills for every feature (token cost of re-loading it each time).
- Check the namespace direction of every new internal type pair before moving on: a recorder (Runner) that uses a helper from Reporting while the renderer (Reporting) uses the recorder is a cycle, found only by drawing the dependency list.
- `dotnet test --logger console;verbosity=minimal` hides a test's console output; the `make` targets therefore never show ConfIT's per-test output unless `TEST_OPTS` raises the verbosity. Mention it wherever the docs tell a reader to "read the console output".
- Mask a secret at capture, not at render: it removes a whole class of "forgot to mask on the new path" leaks.
- Probe a library's actual output before designing around a capability the docs imply: JsonDiffPatch emits no array-move operation for scalars or objects, so a planned `DeltaFormatter` change was impossible and the move had to be detected from the bodies.
- When an algorithm's greedy version is wrong (one actual element satisfying several expected ones), pin the counter-example in a test by name; first-fit passes every simple case.
- A relaxing mode should skip its machinery on the default path, so "default behaviour is byte-for-byte what it was" is true by construction, not by testing.
- A "claiming" rule (a checked value leaves the exact comparison) means a test cannot also expect that value's mismatch in the body diff; write tests that assert one field and diff another when you want both kinds of failure.
- Validate the definition before the request wherever the definition alone decides (unknown operator, operand type, JSONPath syntax) and only defer to evaluation what depends on the response (how many values a path selected).
- `[JsonExtensionData]` turns "unknown keys" into a feature: the operator vocabulary lives in one dictionary and the model never needs a property per operator.
- When a new feature reverses an earlier feature's provisional behaviour, list the old tests that encode it before coding; separate "reversed by the spec" (edit, log) from "weakened by my reading" (do not), as the omitted-body-on-text decision showed.
- Keep an enum member's meaning stable when its tests describe the meaning (`NotJson` = contradicts its label): adding the new kinds beside it left ten unrelated tests untouched.
- Parse untrusted XML with DTD processing prohibited and no resolver, and say so in the converter's summary; DOCTYPE then fails as malformed instead of needing a second code path.
- A test that guards against a deadlock must make the dependency genuinely asynchronous: with a synchronous stub it passed even with the guard removed. Run the red proof (remove the guard, expect the timeout) before trusting it.
- Cleanup code in `Dispose` should guard its own failures separately from the thing it is cleaning up, or one failure leaves the infrastructure running; give it a test that makes the cleanup itself unable to run.
- When a feature gives one fixture's lifecycle a new behaviour (hooks), say how often it runs in terms of the host framework's unit (per fixture instance), not "once per suite".
- A sabotage proof (remove the code under test, expect a red test) is what separates a test that guards a behaviour from one that merely passes: the first "report describes the last attempt" test was green without `Reset()` because the field it looked at is overwritten each attempt; the fix asserted on data that would leak (headers, a stale status when the final attempt gets no response).
- When a loop cannot know an iteration is the last until after the step that decides it, keep the legacy order for the final pass and document the one place the other passes differ, instead of changing the order for everyone.
- A stub that ignores its cancellation token makes a timeout test wait out the stub, not the limit; make the test double observe cancellation as the real handler does.
- Assert delays as lower bounds and "not repeated" as a wide gap between two instants; never as a tight upper bound.
- Check the third-party API you are about to design around against the real assembly (a throwaway reflection probe) before writing the contract into the design doc; the engine's own seam (`IResponseProvider`, log entries with mapping guids) made a library-owned counter simpler than the feature the roadmap named (scenarios).
- When a check is expected to fail sometimes and the evidence arrives asynchronously (a log written just after the response), re-read only the failing result for a short window: passing runs pay nothing.
- A feature that adds a verdict (mock checks) next to a retry loop must run outside the loop, or retries can satisfy the check; say so in the design and prove it with a test where the response already passes but the count is wrong.
- A test that fails for the wrong reason can look like a feature bug (the injected value was right; the scalar-body gap was pre-existing): print what the stubbed service actually received before changing code.
- Probe the engine's real behaviour before designing around a feature the spec says it "has": its built-in faults answered a normal 200, so the spec's connection-level acceptance criteria could not have been met, and the roadmap would have shipped a fault that is not one. A ten-line throwaway test settled it.
- When a seam you added earlier (a response provider) gives you the transport object (`HttpContext`), prefer owning a small behaviour on it to depending on an engine option whose semantics you have not checked.
- A server that logs a request after the response is written (or only once a delayed response completes) cannot be asked "was it called?" until it has; state which calls are not countable (a delayed call the client abandoned) in the docs, and keep the example from asserting it.
- A validator written in two languages (the library and the checker) drifts unless one of them reads its vocabulary from the other's source; the fault names now do, the value rules still do not (accepted, logged).

## Follow-ups noted (out of scope)

- `{{var}}` injected into `path` is not percent-encoded; ResultMatcherTests.cs grew past 600 lines (split later)
- `{{var}}` injected into a scalar (non-object) mock or response `body` string is not substituted (only objects and arrays are walked); it predates this run.
- `tools/check-testcases.py` states the mock-response and `verify` rules a second time (in Python); the fault names are read from the library, the value rules are not.
- Fault behaviour and the fault-drop timing were verified on macOS only; Linux CI will confirm.
- The release version is yours to decide; no tag was made.
