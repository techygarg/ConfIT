# Review Log

## 2026-11-23 — FIX-001 send api.request.params as the query string (3656555)
- **Scope**: 17 files — library Runner/Http (1), unit tests (1), example service + 2 YAML suites + 2 csproj (7), docs/skills/CLAUDE.md/CHANGELOG (7), context doc (1)
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, secure-coding, test-quality, architecture
- **Result**: 0 critical, 0 warning, 7 suggestion
- **Key findings**: merge edges neither tested nor in user docs (key-only pair branch of `DecodedKey`, case/`+` duplicate keys, `#` in path swallows params); docs omit that `{{var}}` in `path` stays unencoded; null/empty value -> `key=` is a DSL call awaiting orchestrator confirmation
- **Strengths**: private pure builder at the existing seam, RFC 3986 encoding of keys and values proven by round-trip through an independent decoder, and example tests that cannot pass vacuously (404 echoes the criteria)

## 2026-11-23 — FIX-002 assert empty response bodies (a0be3a7)
- **Scope**: 36 files — library Matching/Model/Runner-Http + BaseTest (6), pipeline harness H + unit tests (7), example service + 2 YAML suites + 2 csproj (7), docs/skills/CLAUDE.md/CHANGELOG/checker (15), context doc (1)
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality, secure-coding
- **Result**: 0 critical, 0 warning, 8 suggestion
- **Key findings**: `ReadAsStringAsync` can still throw on an unsupported `charset=` before the status check while the reader doc, CLAUDE.md and the flow doc say "never throws"; the `?? JValue.CreateNull()` comment misstates the runtime shape (an omitted body is a JValue null after the JSON round-trip, so it only serves direct callers); the semantic-matcher-on-empty-body decision is pinned by no test and `BodyPresence`'s `_ => null` arm will hide ASSERT-009's new kinds
- **Strengths**: `BodyPresence` runs before the `DeepClone` that drops the annotation, `RunTest` stays a coordinator (net -1 line, public surface untouched), and the red-first harness tests carry a sibling control so "nothing written" is never vacuous

## 2026-11-23 — FLOW-005 generated data and test vars (in-session review)
- **Scope**: 30 files — library Variable/Model/BaseTest (6), unit and pipeline tests (4), two example YAML files and csprojs, Makefile, checker, docs/skills/CLAUDE.md/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, test-quality, secure-coding (generators are not a trust boundary)
- **Result**: 0 critical, 1 warning, 2 suggestion
- **Key findings**: a name repeated inside `vars` is not detected because YAML and JSON both keep the last repeated key (spec AC unenforceable at the injector; documented, open question for the user); `$randomString(n)` has no upper bound; the 2-argument `Inject` does not record vars
- **Strengths**: one `["name"] =` dictionary feeds both the runtime and `tools/check-testcases.py`, and the example `Generators_ReachTheService` pattern fails if any generator changes shape

## 2026-11-23 — FIX-003 verification failure contract (in-session review)
- **Scope**: 28 files — library Matching/BaseTest/root exception (7), unit and pipeline tests (9), Makefile, gate config and `tools/check-package.sh`, csproj files, docs/CLAUDE.md/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality, secure-coding (shell script arguments)
- **Result**: 0 critical, 1 warning, 2 suggestion
- **Key findings**: adding the `Failures` list to the public `MatchResult` record made its synthesized equality compare the list by reference (fixed: `Equals`/`GetHashCode` over verdict and description, plus a test); the exception kept the caller's mutable list (fixed: copied); `ResponseVerifier.Verify` has six parameters, to group into a request record when ASSERT-006 adds more
- **Strengths**: characterization tests were green before any `src/` change and only the one approved test expectation moved; the pack check was proven to fail by putting FluentAssertions back

## 2026-11-23 — TOOL-008 package test-file copy (in-session review)
- **Scope**: 32 files — MSBuild targets and packing, consumer fixture, `tools/pack-check.sh` and `check-package.sh`, both validators, integration example project, Makefile, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, secure-coding (script paths and `rm -rf`), test-quality
- **Result**: 0 critical, 2 warning, 1 suggestion
- **Key findings**: the purge trusted a parsed NuGet path (fixed: abort when it is not a directory); the fixture hardcoded its target frameworks against the rule that tools read them from `src/` (fixed); the scripts' failure paths are proven by recorded manual runs, not automated tests
- **Strengths**: the design was prototyped before it was fixed, and the check was proven red by sabotage (dropped extension, package without targets, example without the import)

## 2026-11-23 — ASSERT-006 response header assertions (in-session review)
- **Scope**: 27 files — Model (HeaderMatcher, ResponseHeaders), Matching (HeaderVerifier, ResponseVerifier, SemanticMatcher.CheckValue), BaseTest, example controller and two example files, checker, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, secure-coding (service-controlled header text meets a test-controlled regex), test-quality
- **Result**: 0 critical, 0 warning, 2 suggestion
- **Key findings**: an invalid header regex throws after the request is sent (as body patterns do; the checker catches it statically); `HeaderVerifier.Verify` allocates empty dictionaries when nothing is listed
- **Strengths**: the verifier still honours `BaseTest.Verify`'s `expectedResponseBody` argument, and the examples were proven red by sabotage and green with no project-file entry

## 2026-11-23 — ASSERT-010 failures that show the request (in-session review)
- **Scope**: 22 files — Runner/Http (HttpExchange, HeaderRedactor, TestHttpClient), Reporting (FailureDiagnostics), BaseTest, config classes, harness and tests, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, secure-coding (secrets in headers, shell quoting), test-quality
- **Result**: 0 critical, 1 warning, 2 suggestion
- **Key findings**: a namespace cycle Runner.Http ↔ Reporting (fixed: `HeaderRedactor` moved beside the exchange); `TestHttpClient.Execute` now builds, records and sends in one method (extract `BuildRequest`); bodies and URLs are printed unmasked by design (documented)
- **Strengths**: masking happens when a header is recorded, so no later output path can leak a secret by forgetting to mask; the existing suite caught the empty-path regression on the first run

## 2026-11-23 — ASSERT-007 subset matching and unordered arrays (in-session review)
- **Scope**: 30 files — Matching (MatchSettings, BodyAligner, ResultMatcher), config classes and validation, TestReader validator, BaseTest defaults, tests, two example files, checker, docs/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality (secure-coding not triggered: no trust boundary)
- **Result**: 0 critical, 1 warning, 2 suggestion
- **Key findings**: a similarity-paired element was identified only by its position in the diff, not by its id as AC 4a asks (fixed: a line names the expected element and its closest match); `AlignArray` is long and `Matches` re-pairs nested arrays at every level, fine for the spec's tens-to-hundreds of elements but quadratic per level
- **Strengths**: the default path is untouched (settings are skipped entirely), and the first-fit trap was pinned by a test where one actual element can satisfy several expected ones

## 2026-11-23 — ASSERT-008 assertion expressions and more matchers (in-session review)
- **Scope**: 30 files — Model (AssertRule, ResponseDocument), Matching (AssertionOperators, AssertionEvaluator, claiming, five built-ins), injector/extractor/BaseTest wiring, tests, two example files, checker, docs/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality (secure-coding not triggered: operands are test data)
- **Result**: 0 critical, 0 warning, 3 suggestion
- **Key findings**: date-like response strings arrive as dates so text operators fail on them (documented); `BaseTest.Log` does not print the assert entries as it does semantic/pattern/ignore; every rule re-selects with JSONPath (fine at test sizes)
- **Strengths**: one operator implementation serves both `matcher.assert` and the new semantic matchers, and unknown operators/operands fail before the request with the valid choices listed

## 2026-11-23 — ASSERT-009 non-JSON response bodies (in-session review)
- **Scope**: 35 files — Model (kinds, document, BodyText), Runner/Http (reader, XmlBodyConverter), Matching (BodyPresence, ResultMatcher, ResponseVerifier), saving, example endpoints and two example files, checker, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, secure-coding (XML parsing of a service-controlled body), test-quality
- **Result**: 0 critical, 0 warning, 2 suggestion
- **Key findings**: XML is parsed with DTDs prohibited and no resolver (no external entities or entity expansion), but nesting depth and size are unbounded, as for JSON; three existing tests were edited because the spec reverses their expectation (logged for the user)
- **Strengths**: the omitted-body default was kept safe where the spec's literal text would have let an unchecked HTML page pass, and the example suites against real services passed unchanged

## 2026-11-23 — FLOW-003 always-run teardown and suite hooks (in-session review)
- **Scope**: 37 files — Reader (TestReader, HookFile), Model (TestCase markers), TestDependencyStore, BaseTest, Config (HooksConfig), SuiteHooks, SuiteHookRunner, BootstrappedSuite, SuiteBootstrapper, tests, three example files, checker, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality (secure-coding not triggered: hook paths come from the suite's own config)
- **Result**: 0 critical, 1 warning, 2 suggestion
- **Key findings**: hooks run once per fixture instance, so two `IClassFixture` classes run setup twice (now documented in suite-setup, logged for review); a runner that cannot be created in `Dispose` would have skipped the infrastructure shutdown (fixed with a guard and a test); the deadlock test passed vacuously with a synchronous stub until the stub became asynchronous (red/green proof recorded)
- **Strengths**: a bad hook path fails before anything starts, naming the config key and the file, and the real-service integration run left no suite data behind after both passes

## 2026-11-24 — FLOW-006 retry, poll-until, delay and timeout (in-session review)
- **Scope**: 30 files — Model (RetryPolicy, TestApi, HttpTestRequest), Runner (ExecutionPlan, TestHttpClient, HttpExchange), BaseTest (SendUntilVerified), ConfITAssertionException, tests, example JobsController and two example files, checker, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality (secure-coding not triggered: the settings are test data, no new input boundary)
- **Result**: 0 critical, 0 warning, 3 suggestion
- **Key findings**: `ExecutionPlan` reaches into `TestHttpClient.HttpMethodOf` for method validation (a small cross-reference between validation and the client); earlier attempts' failures are not shown, only the last (out of scope per the spec, but a flaky poll is harder to read); a rewrapped assertion exception had dropped the original (fixed: kept as `InnerException`)
- **Strengths**: a test without the new keys takes the unchanged path (all 821 earlier tests passed untouched), and sabotage proofs caught a vacuous diagnostics test before it shipped

## 2026-11-24 — MOCK-001 call verification, sequenced responses and strict mocks (in-session review)
- **Scope**: 30 files — Model (CallVerification, TestMock), Runner/Mock (HttpMockServer, CallChecker, MockStub, SequencedResponseProvider), TestCaseResolver, VariableInjector, BaseTest (SendVerifyAndCheckMocks), tests (real WireMock and the pipeline harness), example provider and two example files, checker, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality (secure-coding not triggered: no new input boundary; stub and verify values are test data)
- **Result**: 0 critical, 0 warning, 3 suggestion
- **Key findings**: `MockStub.Label` was stored and never read (removed); `VerifyAsync` re-reads a failure for up to 300 ms because the server logs a call just after writing its response (a failing mock check costs 300 ms, a passing one nothing); a scalar string body is not variable-injected for `response` either, which is a pre-existing gap now also visible in `responses`
- **Strengths**: the WireMock surface was verified against the real assembly before the design named it, sequencing needs no engine state, and five sabotage proofs plus a provider-without-retry proof showed the tests and the example both fail when the code is wrong

## 2026-11-24 — MOCK-002 delays, faults and non-JSON stubs (in-session review)
- **Scope**: 32 files — Model (HttpTestResponse), Runner/Mock (MockFault, MockResponseRules, FaultResponseProvider, HttpMockServer), VariableInjector, BaseTest (one validation call), tests (real WireMock and the pipeline harness), the example provider with its settings and two exception types, two example files, checker, docs/skills/CHANGELOG
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, test-quality, secure-coding (the fault provider aborts a connection from a test-only server; no input from outside the test definition)
- **Result**: 0 critical, 0 warning, 3 suggestion
- **Key findings**: `FaultResponseProvider` hard-codes a 6-byte partial body and a promised length of 100 (fine for a fault, a constant each); `MockResponseRules.Validate` and the checker's `check_mock_response` state the same rules twice (one per language, kept in step by the error text); a delayed call is logged by the server only once answered, which limits `verify` on a stub the service gives up on (documented)
- **Strengths**: the engine was probed before the design was written, which found that its built-in faults answer a normal 200 and would have silently broken the spec; the replacement is a ten-line provider on the seam MOCK-001 already added

## 2026-12-18 — feat/must-have-roadmap vs main (deep branch review)
- **Scope**: 388 files, 57 commits (src/ConfIT read in full for the pipeline, mock, matching, variable, boot and report code; tests, tools and examples sampled and scanned), all layers
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, secure-coding, test-quality
- **Result**: 0 critical, 1 warning, 5 suggestion (net10.0 unit tests 1088/1088; net9.0 1087/1088, the one failure a port race that passes alone; docs.check 0 errors, 3 warnings)
- **Key findings**: `TestPort.GetFree()` then `new HttpMockServer(url)` races a parallel host or test and failed once in `make unit`; definition errors thrown before `RunTest` record no status, so dependents blame "has not run"; whole-string regexes end in `$`, which accepts a trailing newline
- **Strengths**: negative paths are proven through the pipeline harness, and env-var tests are serialised with collections

## 2026-12-18 — feat/must-have-roadmap vs main (deep re-run, lattice 2.4.0; supersedes the entry above, which undercounted suggestions: six, not five)
- **Scope**: 388 files, 57 commits; src/ConfIT read for pipeline, mock, matching, variable, boot, report and header/call checks; tests, tools, examples scanned; `.lattice/` and `.claude/` not reviewed
- **Atoms**: knowledge-priming, learning-harvest, collaborative-judgment, clean-code, architecture, secure-coding, test-quality (DDD not loaded: no domain layer)
- **Result**: 0 critical, 2 warning, 7 suggestion (unit tests: 1 net9.0 failure in the first full run, 1088/1088 on both frameworks in the second)
- **Key findings**: port-reservation race in unit tests (intermittent); request content-header rules (Content-Language, Content-Disposition, ignored Content-Length) untested; Matching and Reader reference each other
- **Strengths**: negative paths proven through the pipeline harness; secrets masked at record time
