# Upgrading

Most of what changed in this release is new capability, and a test file that does not use it behaves as before. Eleven changes are different: they alter what an **existing** suite does, or what a project that references ConfIT must do. This page lists each one, who is affected, and what to do. Scan the headings; an entry that does not describe your suite needs no action.

Entries are grouped under the release that ships them. The changes below are in 4.0.0, a major version because of them. The full list of additions is in the [CHANGELOG](https://github.com/techygarg/ConfIT/blob/main/CHANGELOG.md).

**Before you upgrade**, run your suite once on the current version and keep the result. After upgrading, run it again: a test that now fails is almost always one of the eleven entries below, not a regression.

| If your suite… | Read |
|---|---|
| calls `.Should()` from FluentAssertions, or catches an assertion exception from ConfIT | [FluentAssertions is no longer brought in](#fluentassertions-is-no-longer-brought-in) |
| lists `api.response.headers` | [Response headers are now asserted](#response-headers-are-now-asserted) |
| lists `api.request.params` | [`params` are now sent](#params-are-now-sent) |
| omits `response.body`, or has an `ITestProcessor` | [An omitted `body` now means an empty response](#an-omitted-body-now-means-an-empty-response) |
| asserts a response served as `text/*` | [A `text/*` response is text](#a-text-response-is-text-unless-its-body-is-a-json-object-or-array) |
| compares, matches or injects ISO dates | [Dates stay text](#dates-stay-the-text-the-service-sent) |
| has a test named `teardown` | [`teardown` is a reserved name](#teardown-is-a-reserved-name) |
| registers custom matchers | [Five names are now built in](#five-matcher-names-are-now-built-in) |
| has mock stubs that set a `Content-Type` | [A stub's own `Content-Type` is honoured](#a-stubs-own-content-type-is-honoured) |
| has a mock stub or `verify` with a request `body`, `bodyFromFile` or `graphql` | [A mock's request body is compared exactly](#a-mocks-request-body-is-compared-exactly) |
| references YamlDotNet, Scriban, `Microsoft.AspNetCore.WebUtilities`, `Mvc.Testing` or `TestHost` itself, has a file under `TestCase/` it never registered, writes booleans in params or headers, filters by an environment variable, sets a request `Content-Type` or auth header, puts `{{` in a regex, mocks GraphQL, calls `ResultMatcher` directly, or calls `TestColor`, `DeltaFormatter`, `SemanticMatcher`, `TestCaseResolver`, `VariableInjector`, `VariableExtractor` or the list and dictionary extensions | [Smaller changes](#smaller-changes) |

## 4.0.0 (upgrading from 3.x)

### FluentAssertions is no longer brought in

**Affects** every project that references ConfIT, in particular a test project whose own tests call `.Should()`, and code that catches the exception a failed verification used to throw.

**What changed.** ConfIT no longer references FluentAssertions (version 8 changed to a commercial licence), or any other assertion or test framework. A failed verification is now a `ConfITAssertionException` (an `Exception`), which every test framework reports as a failure. One exception lists **every** failure of the response, where the first failing assertion used to stop the check.

**What to do.**
- If your own tests use `.Should()`, add a `FluentAssertions` package reference to your test project (7.x is Apache-2.0); it used to arrive through ConfIT.
- If you caught FluentAssertions' `AssertionFailedException`, or xUnit's `XunitException`, from a ConfIT verification, catch `ConfITAssertionException` instead.
- A subclass that overrides `BaseTest.Verify` still compiles and is still called. Pass and fail outcomes of existing test definitions do not change.

See [Overriding `BaseTest`](./extending-confit.md#overriding-basetest) and [Several failures in one run](./failure-output.md#several-failures-in-one-run).

### Response headers are now asserted

**Affects** suites that list `api.response.headers`.

**What changed.** The headers were read from a test and never compared with the response. Every listed header is now checked (names ignore case; several values are joined with `", "`; a `null` value asserts that the header is absent).

**What to do.** Run the suite. A test that listed a header the service does not send, or sends differently, now fails with the expected and the actual value. Correct the expectation, or remove the entry if it was never meant to be checked.

See [Response headers](./test-file-format.md#response-headers) and [Header matchers](./matchers-and-patterns.md#header-matchers).

### `params` are now sent

**Affects** suites that list `api.request.params`.

**What changed.** `params` were ignored on the request, so the service never saw them. They are now sent as the URL query string, percent-encoded. A value repeated in both `path` and `params` is sent once, with the `params` value. A `params` entry with a null or empty value is sent as the key with no value (`flag=`).

**What to do.** Run the suite. A test whose `params` used to be ignored now sends them, so the request, and the response it is asserted against, can differ from before. Review those tests.

See [`params` and the query string](./test-file-format.md#params-and-the-query-string).

### An omitted `body` now means an empty response

**Affects** tests that leave out `response.body`, and projects with a custom `ITestProcessor`.

**What changed.** Leaving out `response.body` (or writing `null`) now means "expect an empty body", so a `204 No Content` passes with no `body` key. Such a test used to fail whatever the response. It now fails, with a different message, against a response that has a body. A response with an empty or non-JSON body no longer throws a `JsonReaderException`, and a `charset` .NET does not know is read as UTF-8 instead of throwing before the status is checked.

**What to do.**
- A test that omitted `body` and expected a non-empty response must state the body (or `body: {}` with matchers that claim every field).
- A custom `ITestProcessor.After` now also runs for empty and non-JSON responses. A hook that indexes into the body can throw before the status check; guard it.

See [Empty responses](./test-file-format.md#empty-responses) and [Empty and Non-JSON Bodies](./failure-output.md#empty-and-non-json-bodies).

### A `text/*` response is text, unless its body is a JSON object or array

**Affects** suites that assert a response the service serves with a `text/*` content type whose body is a bare number, boolean, `null` or quoted string (`text/plain` carrying `42`), and suites whose service serves JSON with an XML content type.

**What changed.** The body kind follows the response's `Content-Type`. A `text/*` body is text, so `42` is the string `"42"`, not a number, and `"ready"` keeps its quotes where it used to be `ready`; `null` is the text `null`. JSON served with an XML content type now fails as not valid XML. A JSON object or array served as `text/*`, and anything served as `text/json`, is still read as JSON, as before. A text or XML response with an omitted `body` is no longer a failure when the test states the text with `bodyText`, `matcher.assert` or `matcher.semantic`; with nothing stated, an omitted `body` still means "expect an empty body". `body: OK` now passes against a text response `OK`.

**What to do.** Assert such a response with `bodyText` or `body: "42"`, or correct the content type the service sends.

See [Non-JSON responses](./test-file-format.md#non-json-responses).

### Dates stay the text the service sent

**Affects** suites that compare an ISO date written one way with a response that writes it another way, a `pattern` written against a date as your machine prints it, or a `{{variable}}` holding a date.

**What changed.** A string that looks like an ISO date used to be read as a date value: `2026-01-15T10:30:00Z` and `2026-01-15T10:30:00.000Z` compared equal, a `pattern` saw the date in the machine's culture (`15/01/2026 10:30:00`), `startsWith` and `contains` rejected it as "a date, not text", and a date put into a path or header was written in the machine's culture. A date is now the text the service sent, in the response, in test files, in fixture files and in `vars`, and a number put into text is written the same way on every machine (`1.5`, never `1,5`).

**What to do.** Write an expected date exactly as the service sends it, or check it by shape with `isIsoDateTime` or a `pattern`. A `pattern` written for a culture-formatted date must match the ISO text instead. A custom matcher (`SuiteConfig.CustomMatchers`) or an `ITestProcessor.After` that checks `token.Type == JTokenType.Date` must accept a string; `token.Value<DateTime>()` still works on it.

See [Matchers and patterns](./matchers-and-patterns.md#text-and-choice-matchers).

### `teardown` is a reserved name

**Affects** a test file that has a test named `teardown`.

**What changed.** `teardown` is now a top-level key of a test file, holding the file's cleanup steps.

**What to do.** Rename the test. Loading fails naming the file: `'teardown' is a reserved key in '<file>': it holds the file's teardown steps (step name -> step). A test cannot be named 'teardown'; rename it.`

See [`teardown`](./test-file-format.md#teardown).

### Five matcher names are now built in

**Affects** projects that register custom matchers named `contains`, `startsWith`, `oneOf`, `isUrl` or `isBoolean`.

**What changed.** These names are built-in semantic matchers now. A custom matcher registered under one of them fails when the suite starts with `SuiteBootstrapper`; wired by hand, it fails in the first test that has a `semantic` block.

**What to do.** Rename your matcher, or use the built-in one if it does what yours did. The error is `Custom matcher '<name>' conflicts with a built-in matcher name`.

See [`semantic`](./matchers-and-patterns.md#semantic) and [Custom matchers](./extending-confit.md#domain-specific-matchers--custommatchers).

### A stub's own `Content-Type` is honoured

**Affects** component suites whose mock responses set a `Content-Type` in `headers`.

**What changed.** The JSON content type was applied after a stub's headers, so a custom `Content-Type` was overwritten. It is now the default only when neither `contentType` nor `headers` sets one. A stub that already relied on being served as JSON is unchanged.

**What to do.** Nothing, unless a test relied on the overwrite: a stub that declared another type is now served with it. To keep JSON, remove the header.

See [Text and XML stubs](./mock-interactions.md#text-and-xml-stubs).

### A mock's request body is compared exactly

**Affects** suites whose mock stubs list a request `body`, `bodyFromFile` or `graphql`, or whose `verify` has a `body`.

**What changed.** A text value in the body was read as an unanchored regular expression, and field names ignored case, so the stub `cat` accepted a call carrying `concatenate`, `"4"` accepted `42`, and a value such as `a+b@x.com`, `$5.00` or a GraphQL `query G($id: Int!) { user(id: $id) }` did not match itself. The call's whole body must now equal the stub's: text is compared as written, and field names are case-sensitive like values (key order still does not matter, and two spellings of one instant, `…00Z` and `…00.000Z`, are still the same). A `verify.body` counts calls the same way.

**What to do.** A test that fails with an unmatched outbound request, or a `verify` that now counts fewer calls, had a stub that matched only because its text was a pattern or a field name's case differed. Write the text as the service sends it. If the body varies from call to call, leave `body` out of the stub, or use the `{{variable}}` the test sends.

See [Mock Interactions](./mock-interactions.md).

### Smaller changes

**Affects** only a suite that does one of the things below; each is a line of text or configuration to check.

- **Booleans are sent as written.** `params: { active: true }`, a header `X-Flag: true`, an expected response header `true` and a boolean `{{variable}}` inside a string are now the text `true` / `false`. They were .NET's `True` / `False`. A `matcher.pattern` on a boolean field sees `true` / `false` too, so a regex written as `^(True|False)$` no longer matches; change it. Nothing else to do, unless the service expected the capitalised form.
- **An empty filter variable runs every test.** `TEST_TAGS=` (set but empty, as a CI input left blank) used to skip every test; it now filters nothing, like an unset variable. Spaces around each tag or name are ignored.
- **A request `Content-Type` is sent.** A `Content-Type` in `api.request.headers` used to be dropped, so the body always went as `application/json`. It is now the body's content type.
- **Matcher values take `{{variables}}`.** `matcher.pattern` regexes and `matcher.semantic` parameters are now injected, so a literal `{{` in a regex refers to a variable. Escape it as `\{\{`.
- **`{{$name}}` is always a generator.** A value that contains `{{$` followed by an unknown name now fails with `InvalidGeneratorException`, naming the supported generators.
- **`ResultMatcher.MatchResponseBody`, called directly,** no longer changes the bodies it is given.
- **A test's own auth header is sent alone.** A test that set the auth provider's header (usually `Authorization`) in `api.request.headers` used to send both values joined; it now sends its own. Nothing to do, unless a test relied on the joined value.
- **GraphQL requests no longer get a `Content-Type` header.** The body still goes as `application/json; charset=utf-8`. A GraphQL mock stub no longer requires that header, so it now matches calls it missed before.
- **URLs in `suite.config.yaml` are checked.** An `api.url` (not in an in-process component suite, where the host is in memory), `mock.url` or `readiness.url` without `http://` or `https://` now fails when the config loads, naming the key; it failed later before, without naming it.
- **Mock stubs.** A query in a stub's `path` is now matched (as `params`); it never matched before, so a stub that silently missed may now answer. A number or boolean stub `body` is sent as JSON (`true`), not .NET's `True`.
- **`isIsoDateTime` requires the ISO shape.** A date text in another format (`Sun, 31 May 2026 10:00:00 GMT`, `2026-05-31 10:00:00 UTC`) used to pass because it contained a `T`; it now fails. Use `pattern` for such a format.
- **`extract` selects one value.** A path that selects several used to fail with Newtonsoft's `Path returned multiple tokens`; it now names the variable and the path. Nothing passes that failed before.
- **`ITestProcessorFactory.GetTestProcessor` returns `ITestProcessor?`.** It always could return null (no processor for that test); the signature now says so. An implementation compiles unchanged; code that calls the factory itself and uses the result directly gets a nullable warning (CS8602).
- **Definition mistakes fail before the request.** A `semantic` path with a `*` segment (`items__*__id`), an `extract` or `semantic` path that is not valid JSONPath, and a `greaterThan`, `lessThan` or `hasLength` parameter that is not a number now fail before the request, naming the key. Most failed at run time already; a `*` in a `semantic` path used to work by accident when the array held exactly one element — address it as `items[0]`, or use `pattern`.
- **`depends` is a list.** `depends: CreateUser` fails at load naming the test; write `depends: [CreateUser]`. It failed before too, with an unhelpful message.
- **`bodyFromFile` and `queryFromFile` stay inside their folder.** A name that climbs out of `folders.requestBody` or `folders.responseBody` (`../shared/user.json`) now fails the test, naming the key; a subfolder (`users/create.json`) and a leading `/` work as before. Move the file into the folder, or point the folder setting higher.
- **`isUuid`, `isEmail` and `isIsoDateTime` reject a trailing line break.** A value such as `"…Z\n"` used to pass. Nothing to do, unless a service really sends one.
- **A test that cannot be read is recorded as failed.** It now has a row in the summary, and a test that depends on it is skipped as "prerequisite failed" instead of failing with "has not run".
- **Eight helper types left the public API.** Only code that called them directly is affected; a test file or a `BaseTest` subclass is not.
  - `ListExtensions.ListToString` and `DictionaryExtensions.DictionaryToString` are deleted (the library does not use them): write `"{" + string.Join(", ", list) + "}"` yourself.
  - `SemanticMatcher` (`Apply`, `ValidateSpecs`) is internal: state the check as `matcher.semantic` in a test file, or call `ResultMatcher.MatchResponseBody`, whose `MatchResult.Failures` reports it. Register your own matchers through `SuiteConfig.CustomMatchers`, as before. `SemanticMatcher.Apply` is deleted.
  - `DeltaFormatter` is internal: the text of a body difference is `MatchResult.Description` from `ResultMatcher.MatchResponseBody`.
  - `TestCaseResolver.Resolve` is internal: `JToken.ToTestCase(requestFolder, responseFolder)` or `TestReader` loads and resolves a test.
  - `VariableInjector.Inject` and `VariableExtractor.Extract` are internal: `BaseTest` runs them for every test (`{{variable}}` in the definition, `extract:` after the response); there is no public replacement. `VariableStore` stays public.
  - `TestColor` is internal: it coloured ConfIT's own console output and has no replacement; use your own ANSI codes.
- **Test files are copied automatically.** The package copies every `.yaml`, `.yml`, `.json` and `.graphql` file under `TestCase/` (and `suite.config.yaml`) to the output folder. A file your project never listed, and so never ran, is now copied and run by `TestReader.GetTestsForAFolder`. Move it out of `TestCase/`, or set `<ConfITCopyTestFiles>false</ConfITCopyTestFiles>`. See [Test files are copied automatically](./suite-setup.md#test-files-are-copied-automatically).
- **Package dependencies.** ConfIT now references `Scriban.Signed` 7.2.2 and `Microsoft.AspNetCore.WebUtilities` 2.3.14 directly (the versions WireMock.Net brings in carry known vulnerabilities), and on .NET 9 `Microsoft.AspNetCore.Mvc.Testing` and `TestHost` are 9.0.23. A project that references any of these itself must raise its reference to at least that version, or restore fails with a version conflict (NU1605).
- **YamlDotNet is 18.1.2.** ConfIT now depends on YamlDotNet 18.1.2 (16.3.0 has a known high-severity advisory). A project that references YamlDotNet itself must raise its reference to 18.1.2 or later, or restore fails with a version conflict (NU1605). YAML files read as before; a file nested deeper than 64 levels now fails with a YAML parse error naming the file, instead of saying it "is not a mapping of names to tests or steps".
- **`tools/check-testcases.py` no longer reports unregistered files.** Run `tools/verify-suite.sh` for that.
- **`tools/check-testcases.py` checks more, and reads YAML as ConfIT does.** A suite it passed on 3.2.0 can now get errors, each one a mistake ConfIT itself would fail on: an HTTP method ConfIT cannot send (on a request, or on a stub that has a response), a stub request with no method or path, an invalid regular expression in `matcher.pattern`, a file with a `NaN` or `08` scalar or another text YamlDotNet rejects, and a `suite.config.yaml` that cannot be read. New warnings are only warnings: a key no ConfIT class has (a misspelled `matcher.ignores`), a key written twice in one mapping. Two former errors are warnings now: a digit segment in a `semantic` path (an object key such as `errors__404` is valid) and an `assert` path with `[*]`, `..` or `?(` and no `each` (valid while it selects one value). `yes`, dates, `0x1F` and `1_000` are text for it, as for ConfIT, so a test that used them is no longer flagged.
