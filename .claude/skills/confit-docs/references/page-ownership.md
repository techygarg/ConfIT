# Which page owns what

One concept lives on one page. Every other page links to it and, where behaviour differs in its context, says so in a sentence or two. Two pages explaining the same thing is how docs end up contradicting each other, so find the owner before writing.

## Surface items: the owner by kind

The script (`.claude/skills/tools/check-docs.py`) uses the same map. A mention on another page is fine; a clean run needs the owner page to describe it.

| What | Owner page |
|---|---|
| DSL keys of `api.request` / `api.response`: method, path, headers, body, `params`, `bodyFromFile`, `override`, `statusCode`, `extract` (syntax) | `test-file-format.md` |
| `matcher.*`: `ignore`, `pattern`, `semantic`, `assert` (and every operator), `mode`, `arrayOrder`, `headers`; the built-in matcher names; custom matchers (use) | `matchers-and-patterns.md` |
| `mock:` and everything in it: `interactions`, `request`, `response`, `responses`, `verify`, `strict`, `delayMs`, `fault`, `bodyText`/`contentType` on a stub | `mock-interactions.md` |
| `graphql` block | `graphql-support.md` |
| `retry`, `delayBeforeMs`, `delayAfterMs`, `request.timeoutMs` | `test-file-format.md` (the retry section) |
| `teardown:` (file-level cleanup) | `test-file-format.md` |
| `vars`, `{{variables}}`, `{{$generators}}`, `${ENV}`, extract source paths | `variable-extraction-and-injection.md` |
| `depends:` semantics | `test-dependency-graph.md` |
| `tags`, `TEST_TAGS`, `TEST_NAMES`, filter strategy | `test-filtering.md` |
| `suite.config.yaml` keys (`component:`, `integration:`, `folders`, `filter`, `hooks`, `matcher` defaults, `redactHeaders`), `SuiteBootstrapper`, the MSBuild properties (`ConfITTestFolders`, `ConfITCopyTestFiles`), manual wiring | `suite-setup.md` |
| `startup` command mode, readiness probes, stopping the process | `app-launcher.md` |
| `auth:` profiles and `IAuthTokenProvider` | `auth-profiles.md` |
| `ITestOutputLogger`, `ITestProcessor`, `ITestProcessorFactory`, overridable `BaseTest` members (`Execute`, `Verify`, `SaveApiResponse`, `Log`), `CustomMatchers` registration | `extending-confit.md` |
| Every failure and error message, what it means, what to do; reading the output | `failure-output.md` |
| Runtime order of one test; fixture startup | `test-execution-flow.md` |
| Public exceptions | the page whose feature raises them (variable exceptions: `variable-extraction-and-injection.md`, `ConfITAssertionException`: `failure-output.md` and `extending-confit.md`) |
| Environment variables (`CONFIT_RUN_ID`) | the page of the feature they configure |
| Agent skills, plugin install | `ai-skills.md` |

## Capabilities (example topics) to pages

`python3 .claude/skills/tools/check-docs.py --map` lists the topics. Where each belongs:

| Example topic | Page(s) that must link it |
|---|---|
| `user-lifecycle`, `user-errors`, `query-params`, `delete-user`, `response-headers`, `body-fixtures`, `array-responses`, `non-json-bodies` | `test-file-format.md` |
| `response-matchers`, `nested-structures`, `subset-and-array-order`, `assertions` | `matchers-and-patterns.md` |
| `generated-data` | `variable-extraction-and-injection.md` |
| `depends` | `test-dependency-graph.md` |
| `graphql` | `graphql-support.md` |
| `oauth2` | `auth-profiles.md` |
| `mock-verification`, `mock-faults` | `mock-interactions.md` |
| `retry-and-timeout` | `test-file-format.md`, and the async-work guide when it exists |
| `teardown`, `teardown-and-hooks`, `setup` | `test-file-format.md` (teardown), `suite-setup.md` (hooks), and the rerunnable-suites guide when it exists |

A new example topic gets a row here as part of the update that documents it.

## Pages to create when the gap is real

Reference pages describe one thing exhaustively. These pages answer a task or a question, and they are the usual home of a G6 gap. Create one only when the condition holds; the user approves it first.

| Page | Create when | Sidebar category |
|---|---|---|
| `upgrading.md` | `CHANGELOG.md` `[Unreleased]` has any `Compatibility`, `Behaviour change` or `Breaking` note (the script errors until it exists) | Operations & Extension |
| `troubleshooting.md` | there are recurring symptoms with a known cause; start from `skills/confit-suite-setup/references/troubleshooting.md` and the failure messages | Operations & Extension |
| `rerunnable-suites.md` (guide) | the task "make an integration suite safe to run repeatedly against a persistent environment" is spread over generators, `vars`, teardown, hooks and the second-pass tag | Guides |
| `testing-asynchronous-work.md` (guide) | polling with `retry`, delays and timeouts needs a walkthrough beyond the reference section | Guides |
| `simulating-dependency-failures.md` (guide) | the component-test recipe for slow, dropped, malformed and recovering dependencies spans mocks, faults, sequences, `verify` and strict mode | Guides |

A page is **not** justified by a single key (that is a section), by length alone (split a section out only when it is self-contained), or by wanting a page for a feature.

## Sidebar categories

`website/sidebars.js` is curated by hand. Every category holds at least two docs (a one-item category renders a lopsided card). Today: Get Started, Writing Tests, Assertions & Data Flow, Guides, Startup & Auth, Operations & Extension. A category needs a second doc before it exists, so place a lone page in the category of the concept it serves. The page id is the file name without `.md`. You add or remove a page's id; the categories themselves are `confit-website`'s.

## Length and splitting

A page over 500 lines (the script warns) holds more than one concept. Split by moving a self-contained section to its own page and leaving a short pointer with the link. Anchors that other pages link to must survive: after a move, the script's link check is the safety net. Splitting needs approval.
