# Unit-test audit: `test/ConfIT.UnitTest`

Branch `chore/unit-test-audit`, cut from `e4aaffe`. Scope: the unit project only. Nothing in `src/`, `example/`, `tools/`, `doc/`, `skills/` or `CHANGELOG.md` was touched.

## 1. Summary

The suite is tight. It is deliberately layered (pure logic, real WireMock/HttpClient, pipeline through `BaseTest`), and almost everything that looks duplicated is the same rule proven at two layers. 13 cases (11 tests and 2 Theory rows, 1.4 % of 951) were provably redundant and are removed. About 20 more candidates were examined and kept (section 4), and 2 that were first removed were restored after a documentation cross-check (section 7).

| | Before | After |
|---|---|---|
| Cases per framework (net10.0 / net9.0) | 951 / 951 | 938 / 938 |
| Test methods (`[Fact]` + `[Theory]`) | 815 | 804 |
| `[InlineData]` rows | 177 | 175 |
| Line coverage of `src/ConfIT` | 2283 / 2476 (92.21 %) | 2283 / 2476 (92.21 %) |
| Branch coverage (coverlet counting) | 1688 / 1885 (89.55 %) | 1688 / 1885 (89.55 %) |
| Per-file line and branch counts | | identical for every file |
| New compiler warnings | | none (same warning set, line numbers aside) |
| Run time | about 2 s | about 2 s |

The first baseline run reported 2284 / 1690 because two arms of `TestResultCollector.FormatDuration` (the `ms` and `s` formats) are covered only when a teardown-hook step happens to take 1 ms or more. Four re-runs of the untouched baseline all reported 2283 / 1688, and so did two of three runs of the final tree (the third reported 2284 / 1690). That item is timing noise, not something the removals changed. See section 8.

Removed by category (the lettering is the brief's: A exact duplicate, B subsumed, C Theory row of the same partition, D no behavioural assertion, E near-copy from another feature):

| A | B | C | D | E | Total |
|---|---|---|---|---|---|
| 1 | 8 | 2 | 0 | 2 | 13 |

The saving is clarity, not speed: the whole project runs in about 2 s. The more useful output of this audit is sections 5 and 6: the names that promise more than the test proves, and the code the unit suite never reaches.

## 2. Method and what was measured

1. Baseline: `make unit`, 951 cases on both frameworks, all green.
2. Read every test file (all 51) and the source units they exercise. For each test: unit under test, input class, assertion.
3. Per-method isolated coverage: each of the 815 test methods was run alone under coverlet (`--filter FullyQualifiedName=<method>`, cobertura output), on a copy of the build, three workers in parallel. This gives, per test, the exact set of lines and per-line branch counts it covers. From it:
   - 132 of the 815 methods are the only test covering at least one line, or the strongest test (most branch outcomes) for at least one branch. They were never candidates. The other 683 have no unique line or branch, which is expected in a layered suite and is not by itself a reason to remove anything.
   - 70 groups of tests have identical line and branch coverage. Each group was read by hand (section 6, "clusters").
4. Candidates were then checked for: same unit, same input class, an assertion at least as strong in a named surviving test; zero unique lines and branches; no origin as a bug-fix test (`git log -S`); no citation in `.lattice/` (context docs, specs, decision log) or `doc/`.
5. Batch removal, then three full-suite coverage runs on the final tree, compared with five baseline runs (the original build, re-run). "Lost" means any line with hits in every baseline run that has none in the after run, or any branch count that dropped. Result: nothing lost.
6. One mutation sanity check, to test a claim made in section 5 (a path-agnostic `ignore`). Done on a scratch copy of the repo, not on this branch.

The coverage tooling (small Python scripts over the cobertura XML) and the raw coverage results are not committed; they live outside the repository.

## 3. Removals

All 13 are whole tests or Theory rows. Every surviving test named below is still in the suite and unchanged. "Isolated coverage" is the per-method run from step 3: the removed test's covered lines and branches are a subset of the survivor's where marked `subset`, and in every case no line or branch is covered by the removed test alone.

| # | Removed test (class.method) | Cat | Surviving test that subsumes it | Evidence | Origin |
|---|---|---|---|---|---|
| 1 | `HttpClientTests.HeaderTests.Execute_NullHeaders_DoesNotThrow` | A | `HttpMethodTests.Execute_GetMethod_SendsGetRequest` | Body is the same call: `CreateTestApi("GET")` leaves `Headers` null, 200, `VerifyHttpCall(Get, DefaultPath, Once)`. Identical coverage (subset). | 3f2e4dc (test standardisation) |
| 2 | `HttpClientTests.HeaderTests.Execute_WithCustomHeaders_IncludesHeadersInRequest` | B | `HeaderTests.Execute_WithMultipleHeaders_IncludesAllInRequest` | Same helper `VerifyHttpCallWithHeaders` over three headers instead of one. Identical coverage (subset). | 3f2e4dc |
| 3 | `VerificationPipelineTests.Run_DifferingBodyField_FailsNamingTheFieldAndBothValues` | E | `EmptyBodyPipelineTests.Execute_JsonResponseWithDifferentField_FailsWithFieldDiff` | Same pipeline, same differing `name` field, same fragments (`Response body mismatch:`, field, both values); the survivor also asserts the quoted values. Subset. | b4b5afe (FIX-003) |
| 4 | `RelaxedMatchingTests.Ordered_DifferentOrder_StillFailsAsToday` | B | `Ordered_TwoScalarsSwapped_ReportsBothMovesAndNothingElse` | Two swapped scalars under the default matcher; the survivor asserts the exact failure list (which implies failure). Subset. The ASSERT-007 AC "strict stays as today" is pinned by the survivor. | bbab1e9 (ASSERT-007) |
| 5 | `RelaxedMatchingTests.AnyOrder_RootArrayOfScalars_Passes` | B | `AnyOrder_SameMultisetWithDuplicates_Passes` | Root-level scalar arrays, `arrayOrder: any`; the survivor also counts duplicates. `BodyAligner` does not distinguish string from int scalars. Subset. | bbab1e9 |
| 6 | `ResultMatcherTests.MatchResponseBody_NestedIgnoreField_Passes` | B | `MatchResponseBody_PathScopedIgnore_OnlyRemovesMatchingField` (and `…DeepNestedIgnore_Passes`) | Same two-level `a__b` ignore, same `Passed == true`. Identical coverage group (90 lines). | 3f2e4dc |
| 7 | `ResultMatcherFailureTests.MatchResponseBody_ShortDifferingStrings_ShowsBothValues` | B | `ResultMatcherTests.MatchResponseBody_FieldsDiffer_DescriptionNamesField` | Short differing strings; the survivor asserts field name, `expected:`, `actual:` and the quoted values. Only difference: the removed test passes `new Matcher()` instead of null, and those lines are covered by hundreds of tests. Not a strict subset of the survivor alone (the `new Matcher()` lines), but nothing is unique to it. The long-text case stays in `…LongDifferingStrings_ShowsBothFullValues`. | b4b5afe |
| 8 | `SemanticMatcherTests.ValidateSpecs_CustomMatcherConflictsWithBuiltIn_ThrowsArgumentException` | E | `ValidateSpecs_CustomMatcherNamedLikeANewBuiltIn_ThrowsTheConflictError` | One `BuiltIns` dictionary, one `ContainsKey` check; the survivor asserts the longer message `…conflicts with a built-in matcher name`. Identical coverage (14 lines). | 3f2e4dc |
| 9 | `TestReaderTests.GetTestsForFile_HandlesSpecialCharactersInFilename` | B | `GetTestsForFile_WithValidJson_ReturnsTestCases` | The file is `test-special.json`: a hyphen is not a special character. Same one-file, one-test class; the survivor asserts more. Identical coverage (30 lines). | b7bbeb9 (2025) |
| 10 | `SuiteBootstrapperTests.ForIntegration_Dispose_PrintsSummaryWithoutThrowing` | B | `ForIntegration_DoubleDispose_IsIdempotent` | Same suite, same `Dispose`. The survivor disposes twice (an exception on the first fails it too). The removed test never checked the printed summary, only that nothing was thrown. Subset. | bf206ab |
| 11 | `SuiteConfigurationExtensionTests.ToSuiteConfig_MockEnableLogsTrue_EnablesMockServerLogs` | B | `SuiteConfigurationLoadComponentTests.LoadComponent_MockEnableLogsTrue_ParsesFlag` | The survivor asserts the same `cfg.ToSuiteConfig().EnableMockServerLogs == true` and also the parse. Subset. | a53fc15 |
| 12 | `ResponseBodyReaderTests.Read_JsonContentWithAJsonOrUnknownOrMissingType_IsJson` row `application/vnd.api+json` | C | row `application/problem+json` | `Declare()` has one `type.EndsWith("+json")`. Same partition, no params, no distinct message. | c570fd1 (ASSERT-009) |
| 13 | `ResponseBodyReaderTests.Read_WellFormedXmlWithAnXmlType_IsXmlConvertedToJson` row `application/atom+xml` | C | row `application/soap+xml; charset=utf-8` | One `type.EndsWith("+xml")`; the survivor row also proves parameter stripping. | c570fd1 |

Full-suite evidence for all 13: per-file line and branch counts identical to the baseline re-runs on three runs. Rows 12 and 13 were not measured per row (a Theory is one method in the isolated runs); the argument for them is the single `EndsWith` in `Declare()` plus the full-suite result. No removed test is named in `.lattice/` or `doc/` (checked by full name and by distinctive fragment).

### Rows removed from Theories

Two, both in `ResponseBodyReaderTests` (rows 12 and 13 above). No other Theory lost a row. Theories examined and kept whole are in section 4.

## 4. Borderline: examined, kept

This is the list to check my judgement against. Each satisfies at least one removal criterion but fails another, or I could not rule out a reason to keep it. The cost of keeping each is a few milliseconds.

| Test | Why it looked removable | Why it stays |
|---|---|---|
| `EmptyBodyPipelineTests.Execute_JsonResponseMatchingBody_Passes` | Same input and assertion as `VerificationPipelineTests.Run_StatusAndBodyMatch_Passes`. First removed, then restored. | `.lattice/context/fix-002-empty-response-bodies.md` names it in the acceptance-criteria table ("JSON responses behave exactly as before"). |
| `EmptyBodyPipelineTests.Execute_TextResponseAndJsonStringExpected_Passes` | Same input and assertion as `NonJsonBodyPipelineTests.Run_TextResponseAndTheSameTextAsABody_Passes`. First removed, then restored. | `decisions-for-review.md` and the ASSERT-009 context doc name it as the edited FIX-002 test that pins spec scenario 1. |
| `HttpClientTests.ValidationTests.Create_ValidServerUrl_ReturnsInstance` | Asserts only `NotBeNull` on a factory; `SuiteBootstrapperTests.ForIntegration_MinimalConfig_BuildsContext` also reaches `Create` with a valid URL. | The survivor is one layer up, and the brief says a layer overlap is not a reason. It is the happy-path partner of the invalid-URL Theory. Weakest test I kept. |
| `RelaxedMatchingTests.Ordered_MatchingArrays_RunNoMoveDetection` | Identical coverage and assertion to `ResultMatcherTests.MatchResponseBody_NullMatcher_Passes`; its name overclaims (see section 5). | Only test that equal root arrays pass with no matcher; it is the guard for ASSERT-007's move detection producing no false report if the `diff is not null` guard is ever removed. |
| `TestDependencyStoreTests.CheckPrerequisites_SingleDepPassed_ReturnsNull` | Same coverage group as `…MultipleDepsPassed…` and `RecordStatus_OverwritesPreviousEntry`. | One element is the loop boundary between the empty case and many. |
| `DependencyValidatorTests.Validate_ValidSingleDep_DoesNotThrow` | Identical coverage to `…ValidMultipleDeps…`. | Same loop boundary. |
| `VariableExtractorTests.Extract_NestedBodyField_SetsVariable` | Same class as `…BodyField_SetsVariableInStore`; JSONPath depth is the library's. | Only documents that nested paths work. Kept as documentation. |
| `VariableInjectorTests.Inject_NoVariables_ReturnsEquivalentCopy` | Asserts only that a variable-free path is unchanged. | The only unit-level test that a variable-free `Path` passes through `InjectIntoString` untouched. |
| `TestReaderTests.GetTestsForFile_HandlesNestedJsonProperties` | Identical coverage to `…WithValidJson…` and `…ReturnsNameValuePairs`. | The only one of the three asserting `BeAssignableTo<JToken>` rather than `NotBeNull`. |
| `TestReaderTests.GetTestsForFile_ThrowsOnEmptyJsonFile` and `…ThrowsOnInvalidJsonFormat` | Identical coverage, same exception type. | A zero-length file is a boundary value. |
| `ResultMatcherTests.MatchResponseBody_EmptyPatternDictionary_Passes`, `…EmptyIgnoreList_Passes` | Pass like `…NullMatcher_Passes`. | Each owns a branch nobody else reaches (`ResultMatcher.cs` `ApplyPatternMatcher` line 94 and `ApplyIgnoreMatcher` line 128: empty collection versus null). |
| `ResultMatcherTests.MatchResponseBody_NullExpected_ReturnsFailed` | Weak assertion (`Passed == false`); `…JsonObjectAndNullExpected_…` is stronger. | Only test passing a C# `null` expectation against a non-empty body: the direct-caller contract noted in `ResultMatcher.cs`. Its comment is stale (section 5). |
| `ResultMatcherTests.MatchResponseBody_SemanticMatcherValid_…`, `…PatternMatchesFieldValue_…`, `…IgnoreFields_…` against `…AllThreeMatcherTypes_EachApplied` | The combined test passes only if all three work. | Not the same input class, and a combined test cannot say which of the three broke. |
| `NonJsonBodyPipelineTests.Run_TextWithNothingStatedAboutIt_KeepsTheEmptyBodyDefault` | Same partition as `EmptyBodyPipelineTests.Execute_HtmlResponseAndOmittedBody_…` and a weaker assertion. | ASSERT-009's context log makes "nothing stated keeps the default" a named decision. |
| `ResponseBodyReaderTests.Read_TextContentType_ReturnsItsRawTextMarkedText` (4 rows), `Read_JsonContentServedAsText_IsText` (3 rows) | In `ResponseBodyReader.Declare` all rows take the same `text/*` branch. | The rows document that content which looks like JSON stays text. Cheap documentation of a surprising rule. |
| `ResponseBodyReaderTests.Read_AnyKind_KeepsTheRawTextOnTheAnnotation` (4 rows) | `info.Text` is also asserted for the text and XML kinds elsewhere. | The only test for the JSON kind and for padded whitespace; the theory states the cross-kind rule once. |
| `RetryPipelineTests.Run_InvalidSetting_FailsNamingTheKeyBeforeAnyRequest` (5 rows), `GeneratedDataPipelineTests.Run_BadGenerator_FailsNamingTheProblemAndSendsNothing` (4 rows) | Same wiring class per Theory; the exact messages are asserted in `ExecutionPlanTests` and `ValueGeneratorsTests`. | Each row asserts a distinct message at the pipeline level, and the brief protects distinct messages. If the owner wants a smaller suite, this is the next place to look. |
| `HttpClientTests` `Execute_PostWithBody…`, `Put…`, `Patch…` | Assert only method and status. | The only assertions that the right HTTP method is sent; the query-parameter Theory covers all five verbs but asserts only the URL. |
| `AppLauncherTests.Start_ProcessExitsBeforeReady_…` (`exit 0`) and `…WithErrorBeforeReady_…` (`exit 1`) | Identical coverage, one message. | Exit code 0 is the boundary: a clean exit before readiness must still fail. |

## 5. Findings that are not removals

**Tests that cannot fail for the reason their name gives**

- `ResultMatcherTests.MatchResponseBody_PathScopedIgnore_OnlyRemovesMatchingField` and `…NonWildcardIgnoreWithArraySibling_OnlyRemovesExactPathMatch`: both fields they claim to protect are equal on both sides, so a path-agnostic `ignore` passes them too. Verified by mutation on a scratch copy: with `ResultMatcher.IsParentMatching` returning `true` unconditionally (every property of that name is removed, whatever its parent), all 951 original tests and all 938 current tests stay green. Parent-path scoping of `ignore` and `pattern` has no unit-level guard. (The example suites may have one; this audit did not run them.)
- `RelaxedMatchingTests.Ordered_MatchingArrays_RunNoMoveDetection`: equal arrays produce no diff, so move detection is never reached; the test cannot observe what its name says.
- `SuiteBootstrapperTests.ForIntegration_DoubleDispose_IsIdempotent`: asserts only that nothing throws. Dispose running its work once is proven elsewhere (`BootstrappedSuiteLifecycleTests.Dispose_Twice_RunsTheTeardownHookOnce`).
- `VerificationPipelineTests.Run_NoSettingAnywhere_BehavesAsBefore`: asserts only `Passed == false`.

**Stale comment**

- `ResultMatcherTests.MatchResponseBody_NullExpected_ReturnsFailed` says the "diff against actual returns failure". Since FIX-002 the failure comes from `BodyPresence` ("expected an empty body").

**Flaky tests (pre-existing, not touched)**

- `HttpReadinessProbeTests.TryProbe_ServerReturns500_ReturnsFalse` failed in 2 of 15 full-suite runs of the untouched baseline, and in 0 of 25 runs of its class alone. `MockStubResponseTests.Initialize_MalformedChunkFault_TheCallFailsWhileTheBodyIsRead` failed once in the first isolated pass (815 runs) and not again. The final tree failed 0 of 15 full runs. The cause was not investigated; the common factor is a real socket listener, and the net9.0 and net10.0 hosts run in parallel under `make unit`.

**Looks duplicated, is not**

- `ResultMatcherTests` vs `VerificationPipelineTests` / `EmptyBodyPipelineTests` / `NonJsonBodyPipelineTests`, `SemanticMatcherTests` vs `AssertionOperatorsTests` (`contains`, `startsWith`), `ValueGeneratorsTests` vs `VariableInjectorTests` vs `GeneratedDataPipelineTests`, `ExecutionPlanTests` vs `RetryPipelineTests`, `ResponseVerifierTests` vs the pipeline status-plus-body tests, `FailureDiagnosticsTests` vs `FailureDiagnosticsPipelineTests`: one rule at two layers (logic versus wiring), as designed.
- `SuiteBootstrapperTests.ForIntegration_UnknownEnvironment_…` vs `SuiteConfigurationLoadIntegrationTests.LoadIntegration_UnknownEnvironment_Throws`: the first proves the `environment:` argument is forwarded.
- `EmptyBodyPipelineTests.Execute_NoContentResponseAndNullBody_Passes` vs `…AndOmittedBody_Passes`: `body: ~` and an absent key reach the model differently.
- `TestFilterTests.CreateForTags_TagsProvided_DoesNotPopulateTestNames` and its mirror share coverage with their neighbours but assert the other list.
- `HttpClientTests` percent-encoding Theory (10 rows): each reserved character has a distinct encoded output.
- `ResultMatcherTests.MatchResponseBody_EmptyBodyAndNonNullExpected_FailsNamingEmptyBody` (6 rows `{}`, `[]`, `""`, `0`, `false`, an object): the falsy values are the boundary the spec names ("`body: {}` against an empty response fails").
- `SemanticMatcherTests.Apply_NullExpected_DoesNotThrow` and `ResultMatcherTests.MatchResponseBody_NullExpectedWithSemanticMatcher_DoesNotThrow`: regression guards for a `NullReferenceException`, at two layers.

**Clusters of identical coverage, read and kept** (beyond the ones above)

`XmlBodyConverterTests` (6 tests, 10 lines: nested, single child, repeated child, attributes, leaf types, declaration: distinct assertions); `TestCaseResolverTests` file-loading group (5); `VariableExtractorTests` (4: body, nested, status, number type); `ConfITAssertionExceptionTests`; `HeaderRedactorTests`; `RunIdGeneratorTests`; `MockVerificationTests` strict-mode pairs (distinct assertions: never-called stub is not a failure, three identical unmatched calls make one failure with a count); `HeaderVerifierTests` (case-insensitive name, case-sensitive value, media-type rules); `TestFilterTests`; `ResultMatcherFailureTests.SameInputsTwice…` vs `…SemanticPatternAndDiffAllFail…` (idempotence versus order); `Util.YamlConverterTests` pairs; `HttpClientTests` query-string group (all distinct inputs); `PipelineHarnessTests` (tests of the harness itself: a lying harness would turn every pipeline test into a false pass).

## 6. Gaps: reachable from a unit test, not covered

Coverage figures are those of the stable baseline (2283 of 2476 lines, 1688 of 1885 branches). No test was added. Items in the last block are only exercised by the example suites and are not unit gaps.

**Worth a test**

| Source | What is unguarded | Suggested test |
|---|---|---|
| `ResultMatcher.cs` `IsParentMatching` | Parent-path scoping of `ignore` and `pattern` (mutation in section 5 survives). | `MatchResponseBody_IgnoreOnOneParent_StillComparesTheSameNamedFieldUnderAnother`, `MatchResponseBody_PatternOnOneParent_DoesNotCheckTheSameNamedFieldUnderAnother` |
| `VariableInjector.cs` 167-170 | A `{{var}}` or embedded variable inside a JSON array element (exact reference keeps its type; embedded is stringified). | `Inject_ExactVariableAsAnArrayElement_KeepsTheJsonType`, `Inject_EmbeddedVariableInAnArrayElement_StringifiesIt` |
| `VariableInjector.cs` 48, `UndefinedVariableException.cs` 22 | Collision error with no test name (`(unnamed test)`); `${ENV}` that is not set. | `Inject_VarCollisionWithoutATestName_NamesAnUnnamedTest`, `Inject_UndefinedEnvironmentVariable_ThrowsNamingIt` |
| `BaseTest.cs` 44, 67-69 | The legacy 6-parameter constructor and the protected `Config` accessor that CLAUDE.md says are kept for compatibility: no unit test calls them. | `Constructor_LegacySixParameterOverload_BuildsTheSameContext` |
| `BaseTest.cs` 108 | Skip reason when a prerequisite was skipped rather than failed. | `Execute_PrerequisiteWasSkipped_SaysSkippedNotFailed` |
| `SemanticMatcher.cs` (22 lines, 41 branches) | Failure messages and argument errors: malformed spec without `)` (129-131); `isUuid`/`isIsoDate`/`isIsoDateTime`/`isEmail` on a non-string (139, 158, 170, 214); `isIsoDateTime` with a `T` that does not parse (174-176); `isEmpty`/`isNotEmpty` failure arms (230-235, 245-246); `greaterThan(x)` with a non-number (261); `hasLength` on an object or number, with a bad or malformed parameter (274-299); `oneOf` without a list (188). | `ValidateSpecs_MissingClosingParenthesis_ThrowsMalformedSpec`, `Apply_IsEmptyWithANonEmptyString_ReturnsFailure`, `Apply_GreaterThanWithANonNumericParameter_ReturnsFailure`, `Apply_HasLengthWithAMalformedParameter_ReturnsFailure`, `Apply_HasLengthOnANumber_NamesTheType`, `Apply_IsUuidWithANumber_ReturnsTypeFailure` |
| `AssertionOperators.cs`, `AssertionEvaluator.cs` 110 | `exists: true` on a path that selects nothing; `matches` with a non-text operand; `contains` on text with a non-text operand; type names with an article for boolean and null (138-148). | `Evaluate_ExistsTrueOnAnAbsentPath_FailsSayingNoValueWasSelected`, `ValidateOperand_MatchesWithANumber_SaysItTakesText`, `Contains_TextWithANumberOperand_FailsNamingTheOperand` |
| `BodyPresence.cs` 79, `BodyAligner.cs` 259-262, 272 | A text-kind actual against a JSON string versus a JSON object expectation (unit level, the annotation helper has no Text variant); similarity of nested arrays and mixed types; excerpt truncation for a long unpaired element. | `MatchResponseBody_TextBodyAndJsonStringExpected_Passes`, `MatchResponseBody_TextBodyAndJsonObjectExpected_NamesTheTextResponse`, `AnyOrder_LongUnpairedElement_IsShownAsATruncatedExcerpt` |
| `ResponseVerifier.cs` 60 | `bodyText` mismatch longer than 300 characters is truncated with an ellipsis. | `Verify_BodyTextLongerThan300Characters_IsShownTruncated` |
| `DeltaFormatter.cs` 25, 57, 84 | Date values, deltas that are not objects, array deltas of other sizes. | `Format_DateValue_UsesTheSortableFormat` |
| `HookFile.cs` 49-55 | Hook file that is not valid YAML/JSON, and one whose parse raises `InvalidDataException`, are wrapped with the config key and path. | `Load_HookFileThatDoesNotParse_NamesTheKeyAndTheFile` |
| `CallChecker.cs` 46-47, 52, 70, 86, 105, 113-114, `HttpMockServer.cs` 24-25, 58-60, 74-75 | Header and body restriction branches on verify; the header part of a count failure message; no-closest-stub message; mock logging switch; unsupported method on a mock stub; a null entry in `responses`. | `VerifyAsync_CountRestrictedToAHeader_NamesTheHeaderInTheFailure`, `Initialize_UnsupportedMethod_ThrowsNotSupported`, `Initialize_NullEntryInResponses_NamesTheInteraction` |
| `BuilderExtension.cs` 31-33 | Request-header matching of a mock stub (`request.headers`). | `Initialize_StubWithRequestHeaders_AnswersOnlyCallsCarryingThem` |
| `YamlConverter.cs` 46-50 | A YAML floating-point scalar becomes a JSON float. | `ToJObject_FloatScalar_BecomesAJsonFloat` |
| `OAuth2ClientCredentialsProvider.cs` 47-48 | The `scope` field of the token request. | `Constructor_WithScope_SendsTheScopeField` |
| `SuiteConfiguration.cs` 130-137, `SuiteConfigurationExtensions.cs` 78-81, `Validate.cs` 26 | YAML syntax error in a suite config; missing required section; unknown auth type reaching the extension; neither url nor port in readiness. | `LoadComponent_InvalidYaml_NamesTheFile`, `ToAuthTokenProvider_UnknownType_Throws` |
| `TestResultCollector.cs` 52-65, 89-90, `TestColor.cs` 14, 69 | Summary rendering for skipped results, reasons and second-long durations; colour on/off. `FormatDuration` is covered only by timing luck today (section 8). | `PrintSummary_DurationOfAFewSeconds_ShowsSeconds`, `PrintSummary_SkippedResultWithReason_ShowsTheReason` |
| `SuiteHooks.cs` 51, 63 | Early return for an empty setup or teardown list. | `RunSetup_FileWithNoSteps_SendsNothing` |

**Exercised only by the example suites (not unit gaps)**

`Runner/Http/TestSuiteInitializer.cs` (30 of 30 lines: in-process `TestServer`; `make component`), `SuiteBootstrapper.cs` lines 45-62, 81-94, 138-141 (`ForComponent` and `ForCommand` success paths; component suites), `Runner/Boot/AppLauncher.cs` (62 of 128 lines: process start, readiness polling, kill; `make component.applauncher`), `Extension/StringExtensions.cs` 9 and `Extension/JTokenExtensions.cs` 10-11 (legacy `ToTestCase` helpers), `Contract/IAuthTokenProvider.cs` 5 (an interface declaration line), `SequencedResponseProvider.cs` 22-23 (a guard that definition validation makes unreachable).

## 7. Candidates removed and then restored

Two of the first 15 removed cases were put back after grepping `.lattice/` and `doc/` for names: `EmptyBodyPipelineTests.Execute_JsonResponseMatchingBody_Passes` and `…Execute_TextResponseAndJsonStringExpected_Passes` (reasons in section 4). The branch was rebuilt so that history shows only the 10 commits that remain removals, one per file.

## 8. Risks and limits

- Branch coverage comes from cobertura. A partly covered condition reports `1/2` without saying which side. The before/after comparison therefore detects a lost branch count but not a swap of which side is covered. For the 13 removals each removed test's covered lines are a subset of its survivor's, so a swap is not plausible, but it is not proven.
- Per-method isolated runs are a screen, not proof: some tests depend on process-wide state (variable store, dependency store, `CONFIT_RUN_ID`) that differs when a test runs alone. Proof is the full-suite comparison.
- Timing-dependent coverage: `TestResultCollector.FormatDuration` is covered only when a teardown-hook step takes at least 1 ms, which depends on JIT and ordering. The baseline was re-run four times to separate this from the removals.
- Coverage was measured on net10.0 only. Source is shared; `make unit` is green on both frameworks with 938 cases each.
- One mutation was run (section 5). That is not a mutation-testing campaign. A systematic run would give a better answer to "which tests catch a real defect" than any coverage figure.
- Example suites (component, integration, applauncher) were deliberately not run, so a gap that an example suite closes is reported as a gap, and a unit test redundant with an example test is not identified.
- Documentation cross-check was by test name and by distinctive fragment. Docs that refer to a test only by an abbreviation (`…Read_ContentThatIsNotJson_…`) could be missed.
- The suite takes 2 s. Removing 13 cases changes nothing about run time; the benefit is a smaller surface to read and maintain.
