# Changelog

All notable changes to ConfIT are documented here.
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).
ConfIT uses [Semantic Versioning](https://semver.org/).

---

## [4.0.0] — unreleased

A major version: most of this release is new capability that a suite which does not use it never notices, but some
changes alter what an existing suite or project does. Each one, who it affects and what to do, is in
[Upgrading](doc/upgrading.md). In short:

- **Your C# may need a change.** ConfIT no longer brings in FluentAssertions (add your own reference if your tests call
  `.Should()`), and a failed check is a `ConfITAssertionException`, not a FluentAssertions exception.
- **A suite that passed can now fail**, because something that was silently ignored is now done: `api.response.headers`
  are compared, `api.request.params` are sent, an omitted `body` expects an empty response, `verify` and `strict` need a
  mock server, `isIsoDate` / `isIsoDateTime` require the ISO shape, a mock's request body is compared exactly (text is not a pattern), and a test's own auth header is sent alone.
- **Values arrive as written:** dates stay text, booleans are `true` (not `True`), and a `text/*` scalar is text.
- **New reserved names:** a test named `teardown` fails when its file loads, a custom matcher named `contains`,
  `startsWith`, `oneOf`, `isUrl` or `isBoolean` fails when the suite starts, and a `{{$…}}` that is not a generator
  fails before the test's request.
- **Earlier, clearer errors:** many mistakes that failed mid-run, or passed unchecked, now fail at load or before the
  request, naming the key and the fix.

### Added

- **Delays, faults and non-JSON stubs** — mock stubs answered instantly, with well-formed JSON, every time, so a service's timeout, error-mapping and fallback code could not be tested. A mock response (a stub's `response`, or any entry of `responses`) can now `delayMs` (wait before answering), `fault: emptyResponse | malformedChunk` (drop the connection: the service's HTTP client reports a failed call, with no status or body; a delay applies first), and `bodyText` with `contentType` (a text or XML body sent as written, not JSON-encoded). A sequence can be slow then fast, or faulty then healthy. A faulted call is still counted by `verify` and `strict`. Impossible values and combinations (`delayMs` below 0, an unsupported `fault`, `body` with `bodyText`, `fault` with a body, `contentType` with a `Content-Type` header) fail before the request naming the field, and `delayMs`, `fault` and `contentType` on `api.response` fail the test naming the test and the field. Faults are implemented by ConfIT itself, not WireMock.Net 2.8.0's built-in fault types, which answer a normal 200; no connection-reset fault is offered. See [Slow and broken dependencies](doc/mock-interactions.md#slow-and-broken-dependencies).

  **Behaviour change:** a stub's own `Content-Type` in `headers` is now honoured. The JSON content type was applied after a stub's headers and overwrote it; it is now the default only when neither `contentType` nor `headers` sets one, so a stub that already relied on being served as JSON is unchanged.

  Example coverage: the example provider gains a `TimeoutMs` setting (1000 ms in the component-test settings), maps a timeout to a 504 and a dropped connection or an answer that is not JSON to a 502 (each with the error envelope), and tries a call a second time on a 5xx or a dropped connection. `16-mock-faults.yaml` (in-process) and `05-mock-faults.yaml` (the service as a real process) cover a too-slow dependency, one that keeps dropping the line, one that drops once and recovers, a delay inside a sequence and plain text where JSON is expected. `tools/check-testcases.py` checks the new fields.

- **Call verification, sequenced responses and strict mocks** — a component test could only assert what the service answered: not that it called its dependencies, how often, or with what, a stub always answered the same way (so a dependency that fails once and then recovers could not be exercised), and a call no stub matched was a silent 404. On a mock interaction, `verify: { count | min and/or max, body, headers }` asserts how many times the service called the stub (`count: 0` = never; `body` and `headers` count only the calls that carried them), `responses:` (instead of `response:`) serves a list in call order with the last entry repeating, and `mock.strict: true` fails the test on any outbound request no stub matched, listing the request and naming the closest stub. Each entry of `responses` takes `bodyFromFile`, `override`, `headers` and `{{variables}}` like `response`; sequences advance independently and restart for every test. The mock checks run once, after the last attempt (so a retried test counts every attempt's calls and a retry cannot satisfy a count) and join the status, header and body failures in the one `ConfITAssertionException`; a transport error or a consumer's own exception keeps its type. A definition mistake (both `response` and `responses`, an empty list, `verify` with nothing to count, `count` with `min`/`max`, a negative number, `min` above `max`, `verify` on an interaction with no response) fails before the request, naming `mock.interactions[i]`. A test with no `mock:` block keeps today's behaviour (an unmatched call is a 404 and nothing fails). See [Mock Interactions](doc/mock-interactions.md#serving-several-responses-in-order--responses).

  Example coverage: the example provider tries a dependency call a second time on a 5xx, and `15-mock-verification.yaml` (in-process) and `04-mock-verification.yaml` (the service as a real process) serve a 500 then a 200 from one stub and verify `count: 2`, verify every call of a strict mock once, and count only the calls that carried a body. `tools/check-testcases.py` checks the new keys.

- **Retry, poll-until, delays and a per-request timeout** — ConfIT sent each request once and judged the first response, so a service whose state settles after the call returns (an asynchronous job, a lagging replica) could not be tested without a fixed sleep in C#. `api.retry: { attempts, intervalMs }` now re-sends and re-verifies until the test's own expectation (a body, a matcher or an `assert`) holds or `attempts` sends were made; `attempts` counts every send, so `1` is today's behaviour. A failed verification, a transport error and a timeout are retried; an undefined variable, an unknown matcher or operator, an invalid setting and an unsupported HTTP method fail once, before the first request. `api.request.timeoutMs` gives up on one attempt (a `TimeoutException` naming the limit; a value above `HttpClient.Timeout` is a definition error), and `api.delayBeforeMs` / `api.delayAfterMs` pause once before the first attempt and once after the test, passed or failed. When the attempts run out the failure says `Failed after N attempts` and lists the last attempt's mismatches (a transport error keeps its own exception type, with the count in the printed output), and the request block printed on failure describes the last attempt. Variable injection, `vars`, mocks, `ITestProcessor.Before`, `extract`, the saved response and the result row happen once; `ITestProcessor.After` and the comparison output once, for the attempt that ended the loop. A test without these keys behaves exactly as before. See [Retry, delays and timeouts](doc/test-file-format.md#retry-delays-and-timeouts).

  **Behaviour note:** in a retried test that passes before its last attempt, `ITestProcessor.After` runs after the verification that passed it (a processor that edits the body in `After` can no longer change that outcome); the last attempt and every test without `retry` keep the order `After`, then verification. `tools/check-testcases.py` reports bad pacing values before the suite runs.

  Example coverage: a new jobs endpoint on the example service (pending for two reads, done on the third, counted rather than timed; a slow-first read) and `14-retry-and-timeout.yaml` / `17-retry-and-timeout.yaml` assert `reads: 3` and `reads: 2`, which only holds if the request was really sent that many times; `make integration`'s second pass runs them again.

- **Always-run teardown and suite hooks** — cleanup of the data a run creates was a trailing DELETE test: skipped when a prerequisite failed or a filter hid it, so a failing run left orphaned records, and suite-wide fixtures needed C# in the consumer's fixture. A test file can now end with a `teardown:` block of steps (written like tests, name -> step) that run after the file's tests whenever at least one of them ran, passed or failed, and ignore tag and name filters. A step is skipped, not failed, when a variable it uses was never extracted or its own `depends` did not pass; a step that fails is its own failed row and later steps still run; steps may use the `vars` of tests that failed. `hooks.setup` and `hooks.teardown` in `suite.config.yaml` (under `component:` or an integration environment) name DSL files that run before the suite's first test and when the suite is disposed — before the summary and while the service is still up; values they extract share the variable store. A failed setup step stops the suite from starting, names the step, and stops what the bootstrap had already started; a missing or malformed hook file fails before anything starts. Rows from `TestReader` stay `(testName, JToken, sourceFile)`, so existing test classes and fixtures need no change; a hand-wired suite gets `teardown:` but not hooks. See [`teardown`](doc/test-file-format.md#teardown) and [Suite hooks](doc/suite-setup.md#suite-hooks).

  **Compatibility:** `teardown` is now a reserved top-level key in a test file; a test already named `teardown` must be renamed (loading fails naming the file). A teardown step cannot share its name with a test in the same file (loading fails naming both).

  Example coverage: the integration suite gains `Hooks/setup.yaml` and `Hooks/teardown.yaml` (a suite user the tests read, removed when the suite ends) and both suites a `teardown` file whose steps delete a user (204) and read it back (404); `make integration`'s second pass passes without a wipe. `tools/check-testcases.py` accepts `teardown:` blocks.

- **Text and XML response bodies** — every response body was treated as JSON, so a health endpoint answering `OK`, a legacy service answering XML or a `text/plain` error message could not be asserted, and a body that did not match its label failed with a parser message. The body kind now follows the response `Content-Type`: JSON (`application/json`, anything `+json`) as before, XML (`application/xml`, `text/xml`, anything `+xml`) converted to JSON at `$.body`, any other `text/*` as a string at `$.body`; with no recognised type a body that parses is JSON and anything else is text, so services that omit the header keep working. The raw response text is at `$.bodyText` for every kind (also for `matcher.assert` and `extract`), and the new `api.response.bodyText` is an exact match against it. A body that contradicts its JSON or XML label fails with `response body is not JSON` / `is not valid XML`, the content type and the start of the body; `body: {…}` against a text response says a JSON body was expected and the response was text. XML conversion follows one documented rule (leaves are strings, a repeated element is an array and a single element an object, attributes are `@name`, DOCTYPEs are rejected). `ApiResponseFolder` saves `.txt` for text and `.xml` for XML. See [Non-JSON responses](doc/test-file-format.md#non-json-responses).

  **Behaviour change:** a response served with a `text/*` content type is text unless its body is a JSON object or array (which is JSON, as before; so is anything served as `text/json`): a bare `42` or `true` under `text/plain` is now the string, not a number. Assert it with `bodyText`, `body: "42"` or `matcher.assert` on `$.bodyText`, or correct the service's label. A text or XML response with an omitted `body` is no longer a failure when the test states the text with `bodyText`, `matcher.assert` or `matcher.semantic`; with nothing stated the omitted `body` still means "expect an empty body". `body: OK` now passes against a text response `OK`, which FIX-002 reported as not JSON.

  Example coverage: the example service gains static text and XML endpoints (`/api/examples/text`, `/xml`, `/xml-list`) and both suites a `non-json-bodies` file. `tools/check-testcases.py` accepts `bodyText` and no longer warns about a missing `body` when it is given.

- **Assertion expressions and five more matchers** — a test could state only what exact values, `pattern` and the built-in semantic matchers could say: nothing asserted that a `Location` starts with `/api/user/`, that a status is one of `done` or `failed`, that a list has exactly three items, that every item's age is above 18, or that an id equals a value an earlier test extracted. `matcher.assert` is a list of entries, each a JSONPath over the response as one document (`$.body...`, `$.headers.location`, `$.statusCode`, the same document and paths `extract` uses) with operators as sibling keys: `exists`, `eq`, `ne`, `gt`, `gte`, `lt`, `lte`, `contains`, `in`, `matches`, `startsWith`, `endsWith` and `count`, and `each: true` for a path that selects several values. Several operators in one entry must all hold; operands are variable-injected and keep their JSON type, so `eq: "{{userId}}"` compares with the extracted number; `eq` and `ne` compare type and value, string operators are ordinal and case-sensitive, and a numeric operator on a non-number fails naming the type instead of throwing. A body value an assertion judges leaves the exact comparison on both sides, so it needs no `ignore` and no placeholder. A path that selects several values without `each`, an unknown operator or a bad operand is an error that names the path or the operator and the valid choices; an unknown operator or bad operand fails before the request. Failures read `Assert $.body.name startsWith "Bo": expected it to start with "Bo", actual "Alice"` and join the single failure list after the headers. Five new built-in semantic matchers share the operator code: `contains(x)`, `startsWith(x)`, `oneOf(a,b,c)`, `isUrl` (an absolute `http` or `https` URL) and `isBoolean`. See [Assertions](doc/matchers-and-patterns.md#assertions-assert).

  **Compatibility:** a custom matcher registered under `contains`, `startsWith`, `oneOf`, `isUrl` or `isBoolean` now fails with the existing "conflicts with a built-in matcher name" error; rename it. The 3.0.0 entry below that lists `isUrl` among the shipped matchers was wrong — `isUrl` was not one of the built-ins until now.

  Example coverage: both example suites gain an `assertions` file (a header `startsWith`, `eq` with an extracted id, collection facts over `/api/examples/1`, nested paths over `/api/examples/3`). `tools/check-testcases.py` validates `matcher.assert`, reading the operators from `AssertionOperators.cs`.

- **Subset matching and unordered arrays** — body matching was whole-body equality with arrays compared by position, so every field a test did not care about had to be listed in `matcher.ignore`, any field a service added broke every test that did not list it, and a collection returned in an unstable order could not be asserted without ignoring the whole array. Two new `matcher` settings relax that, per test or for a suite (`matcher:` under `component:` or an integration environment in `suite.config.yaml`; a test's own setting wins): `mode: subset` ignores response fields the expectation does not mention at every depth (an expected field the response lacks still fails, array lengths are kept), and `arrayOrder: any` matches arrays as multisets in both modes (duplicates counted, nested arrays and objects handled, subset rules applied to matched elements). `strict` and `ordered` are the defaults and name today's behaviour; `ignore`, `pattern` and `semantic` keep applying first. Failures stay field-level: an unmatched element is paired with its closest counterpart and diffed field by field, an element with no counterpart is reported on its own, and in the default comparison an element that only moved is named (`an element moved: response position 0, expected position 2`) instead of a cascade of changed values. An unknown value fails when the file is loaded, naming the key and the allowed values. See [Relaxed matching](doc/matchers-and-patterns.md#relaxed-matching-mode-and-arrayorder) and [`matcher` defaults](doc/suite-setup.md#matcher-defaults).

  Example coverage: both example suites gain a `subset-and-array-order` file (subset on a user, `/api/examples/1` listed backwards with only ids and names, nested subset on `/api/examples/4`); no example suite sets a default, so existing tests are as strict as before. `tools/check-testcases.py` rejects unknown values, reading the allowed ones from `MatchSettings.cs`.

- **Failures show the request that caused them** — a failing test printed the actual and expected bodies but not what had been sent, so reproducing a failure meant rebuilding the request by hand from the YAML, the extracted variables, the base URL and the auth configuration, and a timeout or refused connection showed only an exception message. A test that fails after its request was attempted — an assertion, a transport failure, or an error while reading the response — now prints the request (method, absolute URL with its query string, request headers, body), the response status and headers when there is one, the elapsed time in milliseconds and a ready-to-paste `curl` command. Header values are masked as they are recorded: `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, the header the auth provider sets (an `X-Api-Key` is covered without being listed) and every name in the new `redactHeaders` list (`component:` or an integration environment in `suite.config.yaml`, `SuiteConfig.RedactHeaders`) show `***` in the block and in the `curl` line, and a failed header check (`api.response.headers`, `matcher.headers`, `matcher.assert` on `$.headers`) does not quote the value of one of them in its message either. Passing and skipped tests print nothing extra, a failure before any request (an undefined variable) prints no block, and the exception that reaches the test runner keeps its original type. Bodies and URLs are printed as sent: keep secrets in headers. See [The request that failed](doc/failure-output.md#the-request-that-failed) and [`redactHeaders`](doc/suite-setup.md#redactheaders).

- **Response headers are now asserted** — `api.response.headers` was accepted, variable-injected and documented, but nothing compared it: a test that listed `Location: /api/user/42` passed whatever the service sent. Every listed header is now compared with the response. Names ignore case and content headers such as `Content-Type` are found like any other header; a header with several values is compared joined with `", "`; `Content-Type` without parameters is compared by media type (`application/json` matches `application/json; charset=utf-8`); a header written as `~` (null) must be absent. A new `matcher.headers` block validates a header by shape — `pattern` (regular expression) and `semantic` (any built-in or registered matcher that works on text) — and a header named there is checked by its rule alone. Headers you do not list are never checked. Header failures join the single failure list, after the status code and before the body. `extract` of `$.headers.*` is unchanged. See [Response headers](doc/test-file-format.md#response-headers).

  **Behaviour change:** a suite that lists `api.response.headers` it never verified will now fail wherever those headers differ from what the service sends; review those entries when upgrading.

  Example coverage: `POST /api/user` in the example service now answers `201 Created` with a `Location` header (status and body unchanged), and both example suites gain a `response-headers` file that asserts the media type, a `Location` pattern and an absent `X-Powered-By`, then `GET`s the extracted `Location`. `tools/check-testcases.py` validates `matcher.headers` and header value types.

- **Test files are copied to the output folder automatically** — a project that referenced ConfIT had to list every test file, fixture and `suite.config.yaml` in its project file as a `<None Update>` item with `CopyToOutputDirectory`; a file that was not listed was not copied, so `dotnet test` found fewer tests, or none, and reported no error. The ConfIT package now ships MSBuild targets (`build/ConfIT.targets` and `buildTransitive/ConfIT.targets`) that copy `suite.config.yaml` and every `.yaml`, `.yml`, `.json` and `.graphql` file under `TestCase/`, at any depth and at the same relative paths, so a new project needs no entry and a new file is picked up on the next build. Explicit `<None Update>` entries keep working and keep their own `CopyToOutputDirectory` value. Two optional properties: `ConfITCopyTestFiles` (`false` turns the copy off) and `ConfITTestFolders` (semicolon-separated folders replacing `TestCase`). A project that references ConfIT as a `ProjectReference` does not receive package targets and imports `ConfIT.targets` explicitly, as `example/User.IntegrationTests` now does instead of listing 18 files. The automatic copy relies on the SDK's default item globs. See [Test files are copied automatically](doc/suite-setup.md#test-files-are-copied-automatically).

  `make pack.check` now also packs a unique prerelease version, builds a committed clean consumer (`test/PackCheck/Consumer`, net9.0 and net10.0) against it in three variants, fails naming each missing or unexpected file, and purges the version from the NuGet cache; `PACK_CHECK_SDK` runs it on a second SDK. `tools/check-testcases.py` and `tools/verify-suite.sh` accept either setup, and `verify-suite.sh` looks for test files in the folders `ConfITTestFolders` lists.

- **Generated values and test-level `vars`** — a test file could not produce a unique value, so an integration suite that created a user with a fixed email passed once and collided on its second run; the only workaround was a `${RUN_ID}` environment variable the caller had to set. `{{$name}}` generators are now evaluated each time a test runs, anywhere `{{variable}}` works (request path, params, headers and body, the expected response, mock interactions): `{{$uuid}}`, `{{$now}}` and `{{$now(+1d)}}` (UTC ISO 8601; offsets use `s`, `m`, `h` or `d`), `{{$timestamp}}` (Unix seconds), `{{$randomInt(a,b)}}`, `{{$randomString(n)}}`, `{{$randomEmail}}` (an `@example.com` address) and `{{$runId}}` (stable for the process; `CONFIT_RUN_ID` overrides it). Every occurrence is fresh except `$runId`; a generator that is the whole value keeps its type (`$randomInt` and `$timestamp` are numbers, the rest are strings). A new test-level `vars:` block declares values once, in order, so the request, the expected response and the mocks share one generated email; later tests read a var as `{{Test.var}}`, and a test's own var wins over a same-named extracted variable. Vars are stored even when the test fails. An unknown generator or a bad argument throws `InvalidGeneratorException` before the request is sent, naming the generator and listing the supported ones. See [Generated Values](doc/variable-extraction-and-injection.md#generated-values) and [Test Variables](doc/variable-extraction-and-injection.md#test-variables-vars).

  **Reserved syntax:** a `{{...}}` reference that starts with `$` is now always a generator (it could previously only have been an undefined variable), and `vars` is a new test-level key.

  **`$now` is a string**, not a date token: to assert a response field that holds a time use `isIsoDateTime` or a `pattern`.

  Regression coverage: both example suites gain a `generated-data` file whose tests create users with a generated email and check every generator as the service received it; `make integration` now runs the tests tagged `rerunnable` a second time against the same running services, which only passes because nothing in them is fixed. `tools/check-testcases.py` reads the generator names from `Variable/ValueGenerators.cs`, understands `vars` and local precedence, and reports a name defined in both `vars` and `extract`.

### Changed

- **A mock's request body is compared exactly** — a text value in a stub's request body (`body`, `bodyFromFile`, `graphql`) and in `verify.body` was read as an unanchored regular expression, and field names ignored case, so `cat` accepted `concatenate`, `"4"` accepted `42`, and a value such as `a+b@x.com`, `$5.00` or `https://a.b/c?d=e` did not match itself, though the documentation said the whole body must equal the stub's. It is now compared as written: text is the text, and field names are case-sensitive like values (values already were). Two spellings of one instant (`…00Z` and `…00.000Z`) are still the same, as WireMock reads both as dates.

  **Behaviour change:** a stub that only matched because its text was a pattern, or because a field name's case differed, no longer matches, and a `verify.body` that counted such calls now counts fewer. Write the text as the service sends it. See [Upgrading](doc/upgrading.md#a-mocks-request-body-is-compared-exactly).

- **Helpers that were never meant as API are internal** — `ListExtensions`, `DictionaryExtensions` (unused by the library) are deleted, and `TestColor`, `DeltaFormatter`, `TestCaseResolver`, `VariableInjector`, `VariableExtractor` and `SemanticMatcher` are no longer public; `SemanticMatcher.Apply` is deleted. `MatchResult`, `VariableStore` and `TestDependencyStore` stay public. A test file or a `BaseTest` subclass is not affected; only code that called one of these eight types directly is. What to use instead is in [Upgrading](doc/upgrading.md#smaller-changes).

- **YamlDotNet 18.1.2** — ConfIT read YAML with YamlDotNet 16.3.0, which carries a known high-severity advisory (GHSA-r5w3-c3gf-w53h); with this and the two packages lifted from WireMock.Net's transitive versions the library references no package with a known vulnerability. Every YAML file reads as it did, with one exception: a file nested deeper than 64 levels (both versions refuse it) now fails with a YAML parse error naming the file, where it reported that the file "is not a mapping of names to tests or steps". A project that references YamlDotNet itself must raise it to 18.1.2 or later, or restore reports a version conflict. See [Upgrading](doc/upgrading.md#smaller-changes).

- **Every failure in one run, and no FluentAssertions dependency** — `ConfIT` referenced FluentAssertions 8.10.0 for the single call that turned a failed check into a test failure, so every project that added ConfIT also received a package whose licence (version 8 and later) is commercial for most commercial use. The reference is gone: the library, and its package, depend on no assertion library and no test framework. A failed verification now throws one `ConfITAssertionException` (namespace `ConfIT`, derives from `Exception`, so every test runner reports it as a failed test) that lists everything wrong in that run — the status code, each failing `semantic` matcher, each failing `pattern` and the body difference — instead of stopping at the first. One failure is the message on its own; several get an `N verification failures:` header and numbered entries. See [Several failures in one run](doc/failure-output.md#several-failures-in-one-run).

  Behaviour that changes with it:
  - A wrong status code no longer hides the body: both are reported (the test failed before and still fails).
  - A `semantic` matcher on a field the response does not have is a reported failure, not an `InvalidOperationException`; `ResultMatcher.MatchResponseBody` returns a failed `MatchResult` for it.
  - A field that fails its `pattern` is reported on its own line with its path, the pattern and the value, and is left out of the body diff, where it used to appear as an unexplained `<absent>` entry. A `pattern` that addresses no field still passes, so a wildcard path over an empty array keeps working.
  - Two differing strings of 50 characters or more are shown in full as expected and actual; they were shown as a text patch the failure output could not label.
  - `ResultMatcher.MatchResponseBody` no longer changes the response or the expected body it is given. `MatchResult` gains `Failures`, the individual failures behind `Description`.
  - The status line reads `Status code: expected 201 (Created), but the response was 400 (BadRequest)`.

  **Breaking, for consumers:** ConfIT no longer brings FluentAssertions into your test project. If your own tests call `.Should()`, add a `FluentAssertions` reference of your own (7.x is Apache-2.0). Code that caught FluentAssertions' `AssertionFailedException` or xUnit's `XunitException` from a ConfIT verification must catch `ConfITAssertionException` instead. A subclass that overrides `BaseTest.Verify` still compiles and is still called. Pass and fail outcomes of existing test definitions do not change. The release version is decided separately.

  New: `make pack.check` packs the library and fails if its package lists FluentAssertions (`tools/pack-check.sh`); it runs in `make ci` and as a stage of the verification gate. The unit-test project now references FluentAssertions 7.2.0 directly.

- **Registration is checked by `verify-suite.sh` alone** — `tools/check-testcases.py` (released in 3.2.0) and `tools/verify-suite.sh` each carried a copy of the rule for which files reach the output directory, so a missing `<None Update>` entry was reported twice, and the two copies could drift apart. `check-testcases.py` no longer reports registration; `verify-suite.sh` now checks every test folder, the body fixture folders and the suite hook files that `suite.config.yaml` names. If you ran only `check-testcases.py`, run `verify-suite.sh` too. The authoring skills now run it after adding a file.

- **`tools/check-testcases.py` reads YAML as ConfIT does** — with PyYAML installed it read a test file by YAML 1.1's rules, so `yes`, `2024-01-02`, `0x1F` and `1_000` were not text and a valid test with unquoted dates got errors that a machine without PyYAML did not see; without it the bundled reader accepted what ConfIT rejects (`"\d+"` in double quotes, `a: b: c`, a value starting with `@`). Both readers now give a scalar the value ConfIT's YAML reader gives it and refuse what YamlDotNet refuses (a bad escape, `NaN`, `08`, a tab as indentation, a value starting with `@`, a backtick or `%`, `[1,,2]`); `<<` is a plain key, because ConfIT does not merge it; a key written twice in one mapping is a warning, because ConfIT keeps the last without a word; broken JSON, and a `suite.config.yaml` that cannot be read, are reported. The bundled reader says "ConfIT rejects this" (an error) apart from "this small reader cannot read it" (a warning, as before). `tools/test_check_testcases.py` tests both readers and both checkers.

### Fixed

- **Seconds in the suite summary use a point** — a duration of a second or more was written with the machine's decimal separator (`1,5s` on a comma-decimal machine); it is now `1.5s` everywhere.
- **An empty entry in `depends`** — `depends: [~]` (or an empty list item) failed with `ArgumentNullException: Value cannot be null (Parameter 'key')`; it now fails with an `InvalidDataException` naming the test and the file.
- **A disposed mock server leaves its port free** — `HttpMockServer.Dispose` returned about a millisecond before the operating system closed the listening socket, so a server built straight afterwards (the first test of a suite, right after the setup hook's server) could fail with `mock.url … is in use` on a port nobody held. `Dispose` now waits, for at most half a second, until the port is free, as `AppLauncher` does.
- **A test that could not be read counts as failed** — a test with no `api` block, a value of the wrong type, or a `depends` on a test that never ran threw before the pipeline recorded anything: no row in the suite summary, and a test that depended on it reported "has not run in this process", blaming the wrong cause. Such a test is now recorded as failed, so it appears in the summary and its dependents are skipped with "prerequisite … failed".
- **`isUuid`, `isEmail` and `isIsoDateTime` reject a trailing line break** — their patterns ended in `$`, which also matches before a final `\n`, so `"…Z\n"` passed. They now require the end of the text.

- **Dates are text, and text is the same on every machine** — every JSON reader in the library (responses, test files, fixture files, saved responses) turned an ISO-date-looking string into a Newtonsoft Date value. `startsWith`, `contains` and the semantic `startsWith(...)`, `contains(...)` and `oneOf(...)` then failed with `the value is a date, not text`, `matches` and `pattern` saw the date in the machine's culture (`15/01/2026 10:30:00`), and a date from `vars` or `extract` put into a path or header was written the same way. JSON is now read with dates left as strings (`Reader/JsonText.cs`), and a number turned into text (`matches`, `pattern`, `oneOf`, `{{variable}}` inside a string) is written in the invariant culture, so `1.5` is never `1,5`.

  **Behaviour change:** two spellings of one instant (`…00Z` and `…00.000Z`, or two offsets) used to compare equal and now differ; a `pattern` written against a culture-formatted date must match the ISO text. A custom semantic matcher (`SuiteConfig.CustomMatchers`) and `ITestProcessor.After` now receive a date as a string token: `Value<DateTime>()` still works, a `Type == JTokenType.Date` check no longer matches. `isIsoDate` still accepts a date-time at midnight (`2026-05-31T00:00:00`). Mock request bodies keep matching dates as before.

- **A semantic matcher on an array element is evaluated** — `matcher.semantic: { "items[0]": … }` threw `Cannot add or remove items from JProperty` (the element's parent is the array) instead of reporting the result. The element is now judged and replaced with null on both sides, so the indices a later path addresses do not shift.

- **Fixes from the pre-release review** —
  - **Secret headers:** a `matcher.assert` entry on `$.headers` or `$` quoted the secret headers inside it (`Set-Cookie`, `Authorization`, the auth header, `redactHeaders`) when it failed. Those values are now masked like a single secret header.
  - **Asserted array elements:** an `assert` on an array element (`$.body.tags[0]`) leaves the exact comparison, as one on a field always did, so an expected placeholder at that position no longer fails the test.
  - **Call checks need a mock server:** `verify` and `mock.strict` in a suite with no mock server now fail the test before its request, naming the missing server. Before, they passed without checking anything. Plain stubs are still ignored there, as before.
  - **Direct calls to `ResultMatcher.MatchResponseBody`:** they now judge the `matcher.assert` entries on `$.body` themselves. Before, those values were taken out of the comparison without being checked. Entries on the status or the headers still need the test pipeline.
  - **Spaces inside braces:** `{{ name }}` and `{{ $uuid }}` now resolve like `{{name}}` and `{{$uuid}}`. Before, they failed as an undefined variable, and `tools/check-testcases.py` reported the generator form as unsupported.
  - **Semantic `contains` on arrays:** `contains(5)` and `contains(true)` now find the number or boolean in an array, as `oneOf` does.
  - **Booleans are sent as written:** a YAML `true` in `params`, a request or expected header, or a boolean `{{variable}}` inside a string was sent and compared as `True`. It is now `true`.
  - **An empty filter variable filters nothing:** `TEST_TAGS=` (set but empty) skipped every test and the run stayed green. It now runs every test, like an unset variable, and spaces around tags and names are ignored.
  - **A request `Content-Type` is sent:** a `Content-Type` in `api.request.headers` was dropped and the body went as `application/json`; it is now the body's content type. A GraphQL request can set its own, as documented.
  - **A failed startup stops what it started:** when the OAuth2 token request (`ForCommand`) or `onStarted` (`ForComponent`) failed, the launched application or in-process host was left running, holding its port for the next run. It is now stopped first.
  - **Clear errors for an incomplete test:** a test with no `api` block, a request or stub with no `method`, and `depends` written as one name failed with a null reference or an unrelated message. Each now names the test (or `mock.interactions[n]`) and the missing key.
  - **A test's own auth header wins:** a test that set `Authorization` (or the provider's header) in `api.request.headers` was sent with both values joined, so a wrong-token test could not be written. Its own value is now sent alone.
  - **An empty `TEST_ENVIRONMENT` uses `default:`:** a set but empty variable (or `environment: ""`) failed with `No environment ''`. It now falls through to the next source, and an unknown name lists the environments that exist.
  - **Mock stubs:** a query string written in a stub's `path` (`/api/demo?email=a@b.c`) never matched; it is now matched as `params`. A GraphQL stub no longer requires an exact `Content-Type: application/json`, which a client adding `; charset=utf-8` never sent. A number or boolean stub `body` is written as JSON (`true`, not `True`).
  - **AppLauncher:** a start that fails is stopped like a disposed one (the `stopCommand`, the grace period, the port wait), not only by a tree kill, and a readiness timeout shows the app's last output. `readiness.intervalMs: -1` slept forever; `timeoutSeconds` below 1 and a negative `intervalMs` are now rejected.
  - **Clearer startup errors:** an `api.url`, `mock.url` or `readiness.url` that is not an absolute http(s) URL fails when the config loads, naming the key. A failed OAuth2 token request shows the endpoint's error (`invalid_client`), and a `200` that is not JSON names the URL. A YAML test file that holds no tests (empty, comments only, a list) names the file.
  - **Matching:** `gt`/`gte`/`lt`/`lte` compare two whole numbers exactly (an id above 2^53 was rounded to its neighbour); `isIsoDate`/`isIsoDateTime` require the ISO 8601 shape (RFC 1123 text containing a `T`, as in `GMT`, passed); `greaterThan`/`lessThan` on a float beyond `decimal` (`1e300`) is a result, not an `OverflowException`; `ignore` and `pattern` find a field under a parent whose name has a space or a dot (`user profile__id` silently matched nothing, so a `pattern` there passed); a body field named `_t` that differs is reported instead of an empty failure.
  - **`extract`** of a path that selects several values names the variable, the path and the count, instead of Newtonsoft's `Path returned multiple tokens`.
  - **Round-2 follow-ups:** a stub path query with `+` matches the space it encodes and a repeated key is an error; a stub's name in failure messages shows one query; a 200 OAuth2 response that is not JSON is described, never echoed (it can be a form-encoded token); an auth header the test leaves empty no longer switches auth off; `mock.url` may use a wildcard host (`http://*:8888`) and an in-process `api.url` is not URL-checked; a `default:` that is not a name is reported as undetermined; a failed launch whose process already exited does not run the stop command.
  - **Several test classes in one run:** each test starts its own mock server on `mock.url`, so two classes running in parallel collide on the port. That failed after WireMock's 10 s start timeout with a raw bind error; it now fails at once, naming the URL and the fix (one xUnit collection). Each test's console block is written in one piece, so parallel tests no longer interleave their lines. `doc/suite-setup.md` now says how to split a suite over classes (unique test names, one collection fixture, `base.Dispose()`).
  - **Startup and definition checks:** a custom matcher that reuses a built-in name now fails when the suite starts, as the upgrade notes said (it failed inside each test with a `semantic` block); a mock stub with no `path` names the interaction; an ordinary test may not set the `$teardown` marker; numeric checks on an integer beyond `long` compare instead of throwing; `isIsoDateTime` accepts RFC 3339's lower-case `t` and `z`.
  - **Package:** the NuGet package carries a description, license (MIT), project URL, tags and the XML documentation, and its page says how to install it.
  - **Errors that say what to fix:** a JSON test file that does not parse names the file; a missing or malformed `bodyFromFile` / `graphql.queryFromFile` names the key, the file and the folder; an `extract` path with bad syntax, a `semantic` path with a `*` or bad syntax, and a bad `greaterThan` / `lessThan` / `hasLength` parameter fail before the request (they failed after it, or looked like an ordinary assertion failure); an unknown semantic matcher lists the valid names; a value of the wrong type in a test or in `suite.config.yaml` names the test or file and the key; an undefined `{{variable}}` lists the known ones; a prerequisite that has not run says why; `ForComponent` on a `command`-mode config names `ForCommand`; an unsupported stub method names the interaction.
  - **`tools/check-testcases.py` agrees with the library:** teardown steps no longer draw a "no tags" warning (they ignore the filter), any assert path starting with `$` is accepted (one outside the response document is a warning), `exists` on a path selecting several values needs no `each`, an omitted `body` with `assert` or `semantic` is no longer flagged, and `depends` written as one name is an error.

- **`{{variables}}` reach every matcher value** — they were injected into `assert` operands only, so `contains({{name}})` looked for the literal text `{{name}}`. `matcher.semantic` parameters, `matcher.pattern` regexes and `matcher.headers` values are now injected too.

- **The `confit-integration-tests` agent skill loads under a strict reader** — its frontmatter description held an unquoted `: `, which is not valid YAML. It has been that way since the skills were added (released in 3.2.0). `make docs.check` now rejects invalid skill frontmatter.

- **`api.request.params` is now sent** — `TestHttpClient` built every request from `path` alone, so `params` on an API request was injected with variables and then dropped; it only ever took effect on mock interactions, where it matches the query string of an outbound call. Every key and value is now percent-encoded and appended to the request URI — after `?`, or after `&` when `path` already carries a query — so a value such as `a&b` or an extracted `{{var}}` cannot end its own parameter or add another. A key present in both `path`'s query and `params` is sent once, with the `params` value. Missing or empty `params` leave the URI untouched, and mock-side `params` matching is unchanged. See [`params` and the query string](doc/test-file-format.md#params-and-the-query-string).

  **Behaviour change:** a suite that repeated a value in both `path` and `params` now sends it once, with the `params` value. A suite that listed `params` that were previously ignored now actually sends them, so the request — and the response it is asserted against — can differ from before; review those tests when upgrading. A `params` entry with a null or empty value is sent as the key with an empty value (`flag=`), not left out.

  Regression coverage: the example service gains `GET /api/user/search?email=&minAge=`, and both example suites gain a `query-params` file whose tests fail when `params` is not sent.

- **Empty and bodyless responses can be asserted** — `BaseTest` parsed every response body as JSON before it looked at the status code, so a `204 No Content` (or a `201` that answers with only a `Location` header) threw `JsonReaderException` and a `DELETE` could not be tested, and a `500` behind an HTML error page was reported as a parse error instead of a status mismatch. An empty or whitespace-only body is now JSON null and the status code is always checked first. Leave `response.body` out (or write `body: ~`) to expect an empty body: an empty response passes, and one that carries a body fails with `expected an empty body` and shows what arrived. `body: {}` — or any other body — against an empty response fails with `response body was empty`. A body that is not JSON fails with `response body is not JSON`, the content type and the start of the text, and can never pass as a JSON string. `extract` reads `$.statusCode` and `$.headers[...]` from a response with no body, `SaveApiResponse` writes nothing for it, and `ITestProcessor.After` receives a JSON null token. See [Empty responses](doc/test-file-format.md#empty-responses).

  **Behaviour change:** omitting `response.body` now means "expect an empty body". A test written that way previously always failed, because the response was compared with nothing; it now passes against an empty response and fails — with a different message — against one that has a body. A response with an empty or non-JSON body no longer throws `JsonReaderException`, and one whose `Content-Type` names a `charset` .NET does not know is read as UTF-8 instead of throwing before the status is checked. Custom `ITestProcessor.After` hooks now run for empty and non-JSON responses (the old parse exception used to skip them), so a hook that indexes into the body can now throw before the status check. A JSON response checked against a `body` — including one whose body is the literal `null` — behaves exactly as before. `tools/check-testcases.py` no longer reports a missing `body` as an error; it warns only for a `2xx` other than `204`.

  Regression coverage: the example service gains `DELETE /api/user/{id}` (`204`, or the `404` error envelope), and both example suites gain a `delete-user` file that creates a user, deletes it with no `body` key, and reads it back — the delete test fails with `JsonReaderException` when only the library fix is reverted. The unit project gains a pipeline harness that runs a test definition through the real `BaseTest` pipeline against a stub HTTP handler, which is where failure messages are now proven.

---

## [3.2.0]

### Added

- **`mock.enableLogs`** — WireMock request logging is now switchable from `suite.config.yaml` instead of only from fixture code. Beyond debugging a stub that will not match, it turns an unknown dependency surface into a listing: run a component test with no `mock:` block and every outbound call is logged as an unmatched request, which is enough to write the interactions from. Works whatever language the service under test is written in, since it observes HTTP rather than code. See [Mock Interactions](doc/mock-interactions.md#discovering-what-a-service-calls).

- **Agent skills** — three [Agent Skills](https://docs.claude.com/en/docs/claude-code/skills) in [`skills/`](skills), distributed as agent plugins: `confit-suite-setup` (wire a suite), `confit-component-tests` (developer, mid-implementation — works from the controller plus the mocks behind it) and `confit-integration-tests` (QA, post-deployment — black box, works from a spec, collection or live endpoint and assumes no access to the service source). See [AI Agent Skills](doc/ai-skills.md).

- **Plugin manifests** — the repository is its own Claude Code marketplace (`/plugin marketplace add techygarg/ConfIT`, then `/plugin install confit@confit`), and carries a Codex manifest. Further agents are onboarded by adding one manifest directory each.

- **`example/README.md`** — maps the three startup modes to their example projects, states what every suite structurally needs, and lists what is demo-specific so none of it is copied into a consuming project.

- **Validation tooling in [`tools/`](tools)** — `check-testcases.py` statically validates test definitions (missing expected bodies, invalid `depends:`, unresolvable `{{variables}}`, `mock:` blocks in an integration suite, unregistered files, and matcher problems such as an unknown name, a missing closing parenthesis, or a wildcard in a `semantic` path). `verify-suite.sh` checks project wiring. Both exit non-zero on error and run in CI via the new `make skills` target, and both read ground truth from `src/ConfIT/` — supported frameworks, built-in matcher names — rather than hardcoding it.

### Changed

- **Skills read ConfIT's own `example/` and `doc/` instead of shipping templates.** Embedded copies of the fixture, `suite.config.yaml` and `.csproj` drifted from the real projects, so they were removed; each skill now resolves the repository it ships inside and reads the suites CI verifies.

### Fixed

- **`example/User.IntegrationTests`** — `TestReader.GetTestsForAFile` was called with its arguments reversed; removed `AuthTokenProvider.cs`, which implemented `IAuthTokenProvider` but was never referenced, since no `SuiteBootstrapper` overload accepts a custom provider (auth is configured declaratively). The `qa` environment now reads its URL from `${QA_API_URL}` instead of a hardcoded host.
- **`example/User.ComponentTests`** — `appsettings.Tests.json` carried an `environmentVariables` key that nothing reads; `UserDbInitializer.Seed()` had a commented-out body and now seeds real reference data, demonstrating the `onStarted` hook.
- **`example/User.ComponentTests.AppLauncher`** — configuration comments referred to a `Startup.SeedDatabase` method that does not exist, and now describe the actual `IsLocalComponentTests` / `UserDbContext` mechanism; the namespace was aligned with the project folder.

Other than `mock.enableLogs`, the library is unchanged — the skills are distributed as agent plugins, not as package content.

---

## [3.1.0]

### Added

- **GraphQL request support** — a `graphql` block (`query` / `queryFromFile` / `variables` / `operationName`) on `api.request` or on a mock interaction's `request` compiles into the standard `{ query, variables, operationName }` JSON body at test-load time. `method` defaults to `POST` only if unset, and `Content-Type: application/json` is added only if not already present — the rest of the pipeline (matchers, `extract`, `{{inject}}`, mocking) behaves exactly as it does for any other request. See [GraphQL Support](doc/graphql-support.md).

- **Array-wildcard matcher segments** — `ignore` and `pattern` paths accept a literal `*` segment (e.g. `errors__*__path`) to target a field across every element of an array regardless of length, so a variable-length array — such as a GraphQL `errors` list — can be matched without listing an index per entry.

### Changed

- **`ResultMatcher` wildcard matching** — parent-path template construction is hoisted to once per matcher rule instead of once per JSON property visited during tree traversal, and array-index regex normalization is skipped entirely when neither the template nor the path contains an array index.

### Documentation

- **[GraphQL Support](doc/graphql-support.md)** — new reference for the `graphql` block: structure, `query` vs `queryFromFile`, and how it composes into the request body.
- **[Test File Format](doc/test-file-format.md)** and **[Matchers and Patterns](doc/matchers-and-patterns.md)** — updated with the `graphql` block and array-wildcard matcher segment documentation.
- **NuGet package README** — `doc/Package.Readme.md` added as the package description shown on nuget.org.

---

## [3.0.0]

### Added

- **YAML test files** — `.yaml` / `.yml` test definitions alongside JSON. Full DSL parity: all matchers, extract/inject, mock interactions, and tags work identically in YAML. YAML anchors and comments supported.

- **Variable extraction and injection** — `extract` captures response field values; `{{varName}}` injects them into subsequent requests and paths. `${ENV_VAR}` references pull environment values directly into test definitions. Covers the majority of `ITestProcessor` use cases declaratively.

- **Semantic matcher library** — Type-aware named assertions: `isUuid`, `isIsoDate`, `isIsoDateTime`, `isEmail`, `isUrl` *(not actually a built-in until [Unreleased], see ASSERT-008)*, `greaterThan(n)`, `lessThan(n)`, `hasLength(n)`, `isNull`, `isNotNull`, `isNotEmpty`. Custom matchers registered as a `customMatchers` parameter to `SuiteBootstrapper` or via `SuiteConfig.CustomMatchers` in the manual wiring path.

- **Field-level failure output** — Test failures report per-field diffs (expected vs actual, `<missing>`, `<absent>`) rather than raw JSON dumps. Semantic and pattern matcher results are reported separately before the body diff.

- **Suite summary table** — `TestResultCollector` prints a grouped pass/fail table at the end of every suite run, organised by source file with colour-coded results and timing per test.

- **AppLauncher** — Out-of-process service startup via any shell command. Polls HTTP or TCP readiness before running tests. Enables language-agnostic testing: test Go, Node.js, Python, Java, or any HTTP API using the same test definitions. The application manages its own test environment; the test project holds no reference to application internals.

- **Declarative suite configuration** — `suite.config.yaml` with `SuiteConfiguration.LoadComponent` / `LoadIntegration` replaces manual fixture wiring. One file declares API URL, mock URL, folder paths, filter strategy, and startup mode. Integration suites support named environments (`local`, `qa`, `staging`) selected at runtime via `TEST_ENVIRONMENT`. `${ENV_VAR}` interpolation in config values keeps secrets out of committed files.

- **Test Dependency Graph** — `depends:` field on test definitions declares prerequisites within the same file. When a prerequisite fails or is skipped, all dependents are skipped rather than producing cascading errors or misleading `UndefinedVariableException` failures. The skip reason is shown in the suite summary beneath each skipped test (`└─ prerequisite 'CreateUser' failed`). Dependencies are validated at load time — forward references and references to tests in other files are rejected with a clear message naming the test and the file.

- **Declarative Auth Profiles** — `auth:` block in `suite.config.yaml` replaces `IAuthTokenProvider` C# boilerplate for the common auth cases. Three types are supported:
  - `type: bearer` — static token or `${ENV_VAR}` reference; every request carries `Authorization: Bearer {token}`
  - `type: oauth2-client-credentials` — posts to `tokenUrl` at suite startup using `grant_type=client_credentials`; caches the `access_token` for the entire run; throws with endpoint URL and HTTP status if the token endpoint fails
  - `type: api-key` — injects a value into any named request header; `headerKey:` (required) names the header, `value:` supplies the key
  - All types accept an optional `headerKey:` override; bearer and OAuth2 default to `Authorization`
  - `cfg.ToAuthTokenProvider()` extension method on `ComponentConfig` and `IntegrationConfig` constructs the configured provider; returns `null` when no `auth:` block is declared, preserving existing no-auth behaviour

- **net10.0 support** — Library targets both `net9.0` and `net10.0`.

- **`SuiteBootstrapper`** — single-call fixture factory that replaces the manual adapter chain. Three methods cover every suite type:
  - `SuiteBootstrapper.ForComponent<TStartup>(configFile, configureServices?, onStarted?, customMatchers?)` — in-process component suite; `onStarted` callback receives `IServiceProvider` for DB seeding and project-specific init
  - `SuiteBootstrapper.ForCommand(configFile, customMatchers?)` — command/AppLauncher suite; starts the external process, builds auth provider, manages full lifecycle
  - `SuiteBootstrapper.ForIntegration(configFile, environment?, customMatchers?)` — integration suite; selects environment via parameter, `TEST_ENVIRONMENT` env var, or YAML default

- **`BootstrappedSuite`** — disposable wrapper returned by all `SuiteBootstrapper` methods. Holds `TestSuiteContext Context` and `IServiceProvider? Services` (in-process suites only). `Dispose()` prints the suite summary then shuts down infrastructure in the correct order. Reduces fixture boilerplate from 15–28 lines to 5–10 lines.

- **`TestSuiteContext`** — record that bundles the five objects `BaseTest` needs (`HttpClient`, `Config`, `ProcessorFactory`, `Filter`, `ResultCollector`). Passed as a single parameter to the primary `BaseTest` constructor. Supports the `with` expression for augmenting a bootstrapped context (e.g. adding a `ProcessorFactory` on top of a bootstrapped suite).

- **`TestCaseResolver`** — static class in `ConfIT.Reader` that owns file I/O for `bodyFromFile` loading and `override` merging. Replaces the self-mutating `Initialize()` pattern on model types.

- **`MatchResult`** — record in `ConfIT.Matching` that decouples diff computation from assertion. `ResultMatcher.MatchResponseBody` returns `MatchResult` instead of calling FluentAssertions directly; `BaseTest.Verify` owns the single assertion boundary.

### Changed

- **`TestSuiteInitializer` modernised** — Replaced legacy `WebHost.CreateDefaultBuilder()` and manual `TestServer` construction with `WebApplicationFactory<TProgram>`. Generic parameter is the app's entry point class (typically `Startup`); the `TestServerStartup` subclass pattern is eliminated. Service overrides via an optional `Action<IServiceCollection>` callback. `Services` (`IServiceProvider`) replaces the deprecated `TestServer` property.

- **`IAuthTokenProvider`** gains a `HeaderKey()` method with a default implementation of `"Authorization"`. Existing custom providers that only implement `Token()` continue to work unchanged — the default covers the standard bearer case. `TestHttpClient` now calls `HeaderKey()` to determine the header name, making API key auth expressible through the same interface without a separate injection point.

- **`BaseTest` constructor** — primary constructor is now `protected BaseTest(TestSuiteContext context, ITestOutputLogger? logger = null)`. The previous 6-parameter constructor is kept as a delegating overload for backward compatibility; existing subclasses continue to compile without changes.

- **`BaseTest.Config`** — changed from `protected static SuiteConfig Config` to `protected SuiteConfig Config` (instance property). Eliminates a race condition where parallel test classes with different configurations could overwrite each other's static field.

- **`TestFilter.Tags` and `TestFilter.TestNames`** — changed from `List<string> { get; set; }` to `IReadOnlyList<string> { get; init; }`. Filters are immutable after construction; the factory methods (`CreateForTags`, `CreateForTagsFromEnvVariable`, etc.) are the intended construction path.

- **`SemanticMatcher.Apply`** — now returns `string?` (a failure description, or `null` on success) instead of throwing via FluentAssertions. FluentAssertions is invoked only at the `BaseTest.Verify` boundary, decoupling matcher logic from the assertion framework.

- **`TestHttpClient`** — builds a fresh `HttpRequestMessage` per `Execute()` call instead of clearing and repopulating `DefaultRequestHeaders`. Eliminates a thread-safety issue under concurrent request execution.

- **`AuthConfig`** — validation logic moved from `AuthConfig.ValidateAuth()` into `SuiteConfiguration.ValidateComponent` / `ValidateIntegrationEnv`. `AuthConfig` is now a pure data class with no methods.

- **`BaseTest.Execute` accepts raw `JToken`** — new overload `Execute(string testName, JToken test, string? sourceFile)` resolves the token to a `TestCase` internally using the folder paths already present in `_config`. Test classes no longer need to call `test.ToTestCase(Config.RequestBodyFolder, Config.ResponseBodyFolder)` or `test.ToTestCase(null, null)` explicitly — `await Execute(testName, test, sourceFile)` works identically for both component and integration suites. The existing `Execute(string, TestCase, string?)` overload is unchanged.

- **Filter env var naming** — example env var names renamed from `RUN_POOLS` / `RUN_TESTS` to `TEST_TAGS` / `TEST_NAMES` for clarity. These are project-level conventions set in `suite.config.yaml` via the `envVariable:` field, not library constants; any name is valid.

- **Namespace restructure** — types reorganised into purpose-specific namespaces. Consumers using `SuiteBootstrapper`, `BaseTest`, and extension methods are unaffected. Code with explicit `using` directives for the old namespaces must update:

  | Old namespace | New namespace | Types affected |
  |---|---|---|
  | `ConfIT.Server.Dto` | `ConfIT.Model` | `TestCase`, `TestApi`, `MockInteraction`, `HttpTestRequest`, `HttpTestResponse`, `Matcher`, `TestMock` |
  | `ConfIT.Server.Http` | `ConfIT.Runner.Http` | `TestHttpClient`, `TestSuiteInitializer` |
  | `ConfIT.Server.Boot` | `ConfIT.Runner.Boot` | `AppLauncher`, `AppLauncherConfig`, `AppLauncherException`, `ReadinessConfig` |
  | `ConfIT.Server.Mock` | `ConfIT.Runner.Mock` | `HttpMockServer` |
  | `ConfIT.Util` | `ConfIT.Matching` | `ResultMatcher`, `SemanticMatcher`, `DeltaFormatter` |
  | `ConfIT.Util` | `ConfIT.Reader` | `TestReader`, `YamlConverter` |
  | `ConfIT.Util` | `ConfIT.Reporting` | `TestColor`, `TestResultCollector` |

- **`IntegrationEnvironmentConfig` renamed to `IntegrationConfig`** — the type returned by `SuiteConfiguration.LoadIntegration` and used by the `ToSuiteConfig()`, `ToTestFilter()`, and `ToAuthTokenProvider()` extension methods.

- **`BaseRequestResponse` renamed to `HttpPayload`** — the base class for `HttpTestRequest` and `HttpTestResponse`. Direct references must be updated; types accessed through normal test wiring are unaffected.

- **`BuilderExtension` made `internal`** — the WireMock extension methods in `ConfIT.Runner.Mock` are no longer part of the public API.

### Deprecated

- `TestSuiteInitializer.TestServer` — use `TestSuiteInitializer.Services` (`IServiceProvider`) instead.
- `ITestProcessor` / `ITestProcessorFactory` — the `extract` + `{{inject}}` DSL covers the majority of use cases without C#. These interfaces remain for genuinely imperative cases such as request signing or external side effects.

### Removed

- **net8.0 support** — The library now targets `net9.0` and `net10.0` only. Projects still on .NET 8 must upgrade before adopting this release.

- **`BaseRequestResponse.Initialize(string folder)`** and **`ApplyOverride(JToken)`** — file I/O is now handled by `TestCaseResolver`. Model types are pure data carriers. `JToken.ToTestCase(requestFolder, responseFolder)` calls `TestCaseResolver` internally; consumer call sites are unchanged.

- **`ApiInteraction.Initialize(string, string)`** and **`TestCase.Initialize(string, string)`** — same as above.

- **`EnvironmentKeys` class** — the `EnvironmentKeys.TestEnvironment` constant is inlined into `SuiteConfiguration`. Remove any `using ConfIT.Constant;` directives.

### Documentation

- **[Suite Setup](doc/suite-setup.md)** — full rewrite: `SuiteBootstrapper` is the primary path; adapter chain and manual wiring documented as advanced/custom alternatives.
- **[Test Filtering](doc/test-filtering.md)** — full rewrite: leads with the YAML `filter:` block; documents both strategies (`tags` / `tests`), the `envVariable` field, and the untagged-test skip rule.
- **[Auth Profiles](doc/auth-profiles.md)** — fixture code examples updated to reflect `SuiteBootstrapper` and bootstrapped path.
- **[AppLauncher](doc/app-launcher.md)** — fixture code examples updated to `SuiteBootstrapper.ForCommand()`.
- **[Extending ConfIT](doc/extending-confit.md)** — constructor snippets, `ITestProcessorFactory` wiring with `with` expression, and `CustomMatchers` parameter updated.
- **[Test Execution Flow](doc/test-execution-flow.md)** — startup diagrams updated to show `SuiteBootstrapper` as entry point.
- **[Test Dependency Graph](doc/test-dependency-graph.md)** — full reference for the `depends:` field: skip-not-fail semantics, cascading skip propagation, load-time validation rules, and interaction with variable extraction.
