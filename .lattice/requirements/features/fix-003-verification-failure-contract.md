---
feature: Verification Failure Contract
epic: Remove the Capability Ceiling
status: approved
priority: P0
depends_on: []
personas: [library-consumer, test-author]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [FIX-003] Verification Failure Contract

## Problem Statement

ConfIT's package depends on FluentAssertions 8.10.0 for one call: turning a failed check into a test failure. Version 8 and later of FluentAssertions carry a commercial licence for most commercial use, and the dependency flows to every project that references ConfIT, so an open-source test library hands its users a licence decision they never made. The same call is why a failing test shows only one thing wrong at a time: a wrong status code throws before the body is looked at, the semantic matchers stop at the first failing field, a semantic matcher on a field the response lacks throws a different exception type altogether, and a field that failed its `pattern` surfaces only as an unexplained `<absent>` line in the diff. Matching also edits the tokens it is given, so the expected body is not the one the author wrote by the time a failure is reported, which blocks every feature that needs to look at a response more than once (retries, call verification, request diagnostics). Five later features (ASSERT-006, ASSERT-007, ASSERT-010, FLOW-006, MOCK-001) build on one verification path, so that path has to exist first.

## User / Personas

**library-consumer** — a developer or company that adds ConfIT to a test project. Needs the package to bring no licence obligation with it, and a failing test to fail in the usual way for their test framework.

**test-author** — a developer or QA engineer fixing a failing test definition. Needs one run to say everything that is wrong with a response, so they do not fix the status code, rerun, then discover the body was wrong too.

## Scope

**In scope:**
- ConfIT stops referencing FluentAssertions: the project file, the package's dependency list and every source file. Nothing in the library references a test framework either.
- One public failure type, `ConfITAssertionException`, thrown by a failed verification. It reports every failure found in that run in one message: the status code, each failing semantic matcher, each failing pattern, and the body difference.
- A semantic matcher whose field is absent from the response is reported as a failure that names the field and the matcher, instead of throwing `InvalidOperationException`.
- A field that fails its `pattern` gets its own failure line that shows the pattern and the value, instead of a bare `<absent>` entry in the diff.
- Differences between two long text values (50 characters or more) are labelled as expected and actual instead of being mislabelled as a text patch.
- Matching no longer changes the response or the expected body it is given.
- `MatchResult` carries the individual failures alongside its existing description.
- `ConfIT.UnitTest` references FluentAssertions 7.2.0 explicitly (Apache-2.0), so the unit tests keep their assertion syntax without the library's reference.
- A `make pack.check` target, part of the verification gate, that packs the library and fails if its package lists FluentAssertions.
- The CHANGELOG and docs say what changed for consumers.

**Out of scope:**
- Response header assertions (ASSERT-006), subset and unordered matching (ASSERT-007), assertion expressions (ASSERT-008), failures that show the request (ASSERT-010), retries (FLOW-006), call verification (MOCK-001). They plug into this path afterwards.
- Collecting failures across several tests. Each test still fails on its own; this feature reports every failure inside one test.
- Changing what passes or fails. Every response that passed before passes now, and every response that failed still fails.
- Making the verifier or the failure model public beyond the one exception type and `MatchResult.Failures`.
- Copying a consumer's test files into their build output (TOOL-008), which later extends the same `pack.check` target.

## Boundary Conditions

- A run with exactly one failure still produces a `ConfITAssertionException`, and its message begins with that failure.
- A status code mismatch no longer hides a body mismatch: both are reported when both are wrong.
- When a body is empty or not JSON the existing messages (`expected an empty body`, `response body was empty`, `response body is not JSON`) are kept word for word and are reported with the status code failure if there is one; the other body checks do not run on a body that has no JSON content.
- A semantic matcher's field is excluded from the diff whether the matcher passes or fails, so one wrong field is reported once, as a semantic failure.
- A field that fails its `pattern` is reported once, as a pattern failure, and is excluded from the diff for the same reason.
- A `pattern` for a field the response does not have is not a failure, as today: a wildcard path such as `errors__*__path` over an empty array must keep passing, so an absent pattern field stays silent.
- A custom semantic matcher registered through `SuiteConfig.CustomMatchers` is reported with the same line shape as a built-in one.
- The diff of two strings shorter than 50 characters is unchanged.
- A matcher specification that is itself invalid (an unknown matcher name, a missing closing parenthesis) is still a definition error thrown before the request is sent, not a verification failure.
- The name `ConfITAssertionException` lives in the root namespace `ConfIT`, next to `BaseTest`.

## Assumptions

- No consumer depends on the exception type FluentAssertions threw. xUnit treats any exception from a test as a failure, so test outcomes do not change; a consumer who caught the old type will see a compile or catch difference and is covered in the CHANGELOG.
- Consumers whose own test code uses `Should()` through ConfIT's transitive reference add their own reference. The CHANGELOG states this as a breaking change.
- FluentAssertions 7.2.0 is available from nuget.org when the unit tests restore; it is not in every local cache.
- `BaseTest.Verify` stays a `protected virtual` method that consumer subclasses may override, with its current parameters.

## Scenarios

### Scenario 1: A consumer adds ConfIT without a FluentAssertions dependency

The package no longer carries the licence question.

**Acceptance Criteria:**
- Given the packed ConfIT package, when its dependency list is read for every target framework, then FluentAssertions is not in it
- Given the library's project file and source files, when searched, then neither FluentAssertions nor any test framework is referenced
- Given a consumer test project that references ConfIT and no assertion library, when it builds and runs a suite, then it builds and the suite passes without any added package
- Given `make pack.check`, when FluentAssertions is added back to the library project, then the target fails and names the package
- Given the unit-test project, when it restores, then FluentAssertions 7.2.0 is a direct reference and every existing unit test compiles and runs unchanged

### Scenario 2: One run reports every failure

The author sees all of what is wrong with a response at once.

**Acceptance Criteria:**
- Given a response with the wrong status code and a body that differs from the expected body, when the test runs, then one `ConfITAssertionException` is thrown whose message contains the expected and actual status code and the body difference
- Given two semantic matchers that both fail, when the test runs, then the message contains one line for each, naming the field, the matcher specification and the reason
- Given one failing semantic matcher, one failing pattern and a differing field, when the test runs, then all three appear in the message and none appears twice
- Given a response that passes every check, when the test runs, then no exception is thrown and the output is the same as before
- Given a failing test, when the failure reaches xUnit, then the test is reported as failed with the exception's message shown in full
- Given a response with an empty body that should have had one, when the test runs, then the message contains `response body was empty`, unchanged from before this feature

### Scenario 3: Absent and non-matching fields are reported plainly

The author is told which field and which rule failed, in one consistent shape.

**Acceptance Criteria:**
- Given a semantic matcher on a field the response does not have, when the test runs, then the test fails with a message that names the field, the matcher specification and says the field was absent from the response
- Given the same case called directly through `ResultMatcher.MatchResponseBody`, when it runs, then it returns a failed `MatchResult` with that message instead of throwing
- Given a `pattern` for a field whose value does not match, when the test runs, then the message shows the field's path, the pattern and the value that did not match, and the diff does not also list that field as `<absent>`
- Given a `pattern` for a field the response does not have, or a wildcard `pattern` over an empty array, when the test runs, then it passes, as it does today
- Given a custom semantic matcher that fails, when the test runs, then its failure uses the same line shape as a built-in matcher's
- Given an unknown matcher name or a malformed matcher specification, when the test runs, then it still fails before the request is sent, with the existing message

### Scenario 4: Long text differences read correctly

**Acceptance Criteria:**
- Given an expected and an actual string that differ and are each 50 characters or longer, when the test runs, then the message shows both full values labelled expected and actual
- Given two differing strings shorter than 50 characters, when the test runs, then the message is the same as before this feature

### Scenario 5: Matching leaves its inputs alone

**Acceptance Criteria:**
- Given an expected body with an `ignore` list, a `pattern` and a semantic matcher, when it is matched against a response, then the expected body is equal afterwards to what it was before
- Given the same expected body and response matched twice in a row, when both calls run, then both give the same result
- Given an actual response matched through `MatchResponseBody`, when the call returns, then the response token is equal to what it was before the call

### Scenario 6: Existing suites behave as they did

**Acceptance Criteria:**
- Given every test in the component, AppLauncher and integration example suites, when they run, then each passes with no test definition edited
- Given the unit tests that existed before this feature, when they run, then each passes, except the one that pinned the absent-field throw, which now asserts the failed result with the same message
- Given `BaseTest`, when a consumer subclass overrides `Verify` with its existing signature, then it compiles and is called as before
- Given `MatchResponseBody` and `MatchResult`, when a consumer calls them with their existing parameters, then they compile, and `MatchResult.Passed` and `MatchResult.Description` hold what they held before for every case other than the absent-field one

## Implementation Notes

1. Characterization — tests through the pipeline harness that pin today's outcomes (which responses pass and fail, and the messages the later slices keep) before anything changes.
2. Failure model and verification path — the failures, the single exception, `MatchResult.Failures`, and `Verify` building one report.
3. Matching that reports all failures and changes nothing — semantic, pattern and diff steps work on copies and each add their failures.
4. Message quality — pattern lines, the absent-field line and the long-text diff.
5. Package swap and gate — FluentAssertions out of the library, 7.2.0 into the unit tests, `make pack.check` and its verification stage, docs, CHANGELOG and the CLAUDE.md dependency table.

## Technical Constraints

- `BaseTest` keeps both constructors and the signatures of `Execute`, `Verify` and `SaveApiResponse`. `MatchResponseBody` and `MatchResult` keep their existing members and gain only an init-only `Failures`. Public API only gains overloads or members, never optional parameters on an existing method.
- The library references no test framework. The exception derives from `Exception`.
- Compiles and behaves identically on net9.0 and net10.0. No new NuGet dependency.
- Test rows keep the 3-column `(testName, JToken, sourceFile)` shape; `TestHttpClient` is untouched.
- The failure model and the verification path are internal. The only new public names are `ConfITAssertionException` and `MatchResult.Failures`.
- The three pipeline-order docs (`doc/test-execution-flow.md`, CLAUDE.md "Core Components" and `.lattice/insights/architecture.md` "Current Architecture") change in step with the code; `doc/failure-output.md` documents the new message and what it replaces.
- The characterization tests (Scenario 6) are written and green before any `src/` change; the existing tests are never weakened, and the one edited test keeps its message assertion.
- Example coverage: the example suites must pass unchanged. A negative path cannot live there, so every failure message is proven in the pipeline harness (`test/ConfIT.UnitTest/Pipeline/`). `tools/check-testcases.py` needs no change unless the design adds a DSL field, which it does not.
- Defer rather than compromise if FluentAssertions 7.2.0 cannot be restored, or the swap forces a change to a public signature.

## Open Questions

- [x] Does an absent semantic field really change from a thrown exception to a failure? Decision: yes. Reason: the roadmap (section 3.1) specifies it, and a thrown error aborts the collection that this feature exists to do. The test pinning the throw (`ResultMatcherTests.cs:486`) changes to assert the failed result with the same message; this is the one edited expectation, and it is reported to the user at the design checkpoint.
- [x] Where does the pack check live, when the roadmap adds the `pack` stage in TOOL-008? Decision: FIX-003 adds a minimal `make pack.check` (pack, then fail if the nuspec lists FluentAssertions) and the `pack` stage in `.lattice/verification.yaml`; TOOL-008 extends the same target with the consumer-copy check. Reason: this feature's own acceptance criterion needs a check that can fail, and the roadmap's order puts FIX-003 first. The roadmap line moves from TOOL-008 to this feature; flagged for the user.
- [x] Does `ConfITAssertionException` derive from `XunitException`? Decision: no, from `Exception`. Reason: the library must not reference a test framework, and xUnit reports any exception as a failed test.
- [x] Priority. Decision: P0. Reason: it removes a licence obligation from every consumer and gates five features.
- [x] What does the combined message look like? Decision (design stage): one failure is the message on its own; several get a count header and numbered entries. See the context doc.

## Links

- Design: [fix-003-verification-failure-contract.md](../../context/fix-003-verification-failure-contract.md)
- Design override: none — the L4 contracts match this spec
- Design alignment: L4 consistent with requirement spec — no overrides.
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 3.1 (verification foundation) and section 4, item 3 (FIX-003)
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md)
- Builds on (shipped): [ASSERT-002 Field-Level Failure Output](assert-002-field-level-failure-output.md) — the diff formatting this feature keeps; [FIX-002 context](../../context/fix-002-empty-response-bodies.md) — `BodyPresence`, the check this feature absorbs into the verification path
- Required by: [ASSERT-006 Response Header Assertions](assert-006-response-header-assertions.md), [ASSERT-007 Subset Matching and Array Order](assert-007-subset-matching-array-order.md), [ASSERT-010 Failures That Show the Request](assert-010-failure-request-diagnostics.md), [FLOW-006 Retry, Poll-Until, Delay and Timeout](flow-006-retry-poll-delay-timeout.md), [MOCK-001 Call Verification and Sequencing](mock-001-call-verification-and-sequencing.md)
- Related: [TOOL-008 Package Test-File Copy](tool-008-package-test-file-copy.md) — extends the `make pack.check` target this feature creates
- Epic index: [remove-the-capability-ceiling.md](../epics/remove-the-capability-ceiling.md)
