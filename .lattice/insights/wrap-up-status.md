# Where `feat/must-have-roadmap` stands

Written 2026-12-01 to close this stretch of work. It says what is complete, what needs a decision and what is left for later. It is a snapshot: the commands under "Check it again" are the live answer.

## Verification

Run on the tree at `e1ab00a` (macOS, .NET SDK 11):

| Check | Result |
|---|---|
| Gate (`.lattice/verification.yaml`, 7 stages) | all passed |
| Unit tests | 941 on net10.0 and on net9.0 |
| Component / AppLauncher / integration | 86 / 17 / 76 (integration passes twice, the second time without a database wipe) |
| Package check | no FluentAssertions dependency; ships `ConfIT.targets`; clean consumer builds |
| `make docs.check` | 0 errors, 3 warnings (three pages over 500 lines) |
| `make examples.check` | 140 capabilities: 130 demonstrated, 0 gaps, 6 pending, 4 waived |
| Tool tests | 13 + 15 + 30 + 14 pass |
| Website build | succeeds |
| Skill frontmatter | all six skills pass skill-creator's validator |

Checked after the pull request opened (2026-12-01, tree at `b728d36`):

- CI passed on Linux (run `46664645453`) with the same test counts, and CodeQL reports no open alerts. The runner built with its newest SDK, 11.0.100, although the workflow installs 9 and 10.
- The same 7-stage gate passed on macOS with SDK 10.0.404 pinned.
- The publish job's pack step (run from `src/ConfIT`) passed on macOS with SDK 10.0.404, after `src/global.json` was changed to accept it.

**Not verified:** the publish job itself runs only on a `v*` tag, so it has not run for this branch. The skills' eval cases have never been run.

The branch's commit messages were rewritten on 2026-12-01 (co-author lines removed, code unchanged), so hashes here and in the other records are the new ones.

## Complete

| Area | What |
|---|---|
| Must-have roadmap | 14 features (`TOOL-003` excluded by decision), each with a spec, a design note, unit tests, examples and a review. Record: `must-have-run-ledger.md` |
| Unit tests | redundancy audit (13 removed), three flaky tests fixed, path-scoped `ignore` pinned |
| Documentation | two audits; upgrade guide, three how-to guides, troubleshooting; every audit gap closed except splitting the three long pages (declined) |
| Examples | every capability the checks know about is shown or has a stated reason; the examples added to close a reported gap were checked by breaking their subject and seeing them fail (not every copied twin test) |
| Capability manifest | `tools/capabilities.yaml` and the two checks that read it |
| Maintainer skills | `confit-docs`, `confit-examples`, `confit-feature`; reference in `.claude/skills/README.md` |
| Shipped skill fix | `confit-integration-tests` had invalid frontmatter (since it was added; in `v3.2.0`). Fixed and now checked |
| Release SDK pin | `src/global.json` rolls forward to any 10.0 feature band. It accepted only `10.0.1xx`, and the publish job packs from `src/` |

## Before merging and releasing (your decisions)

1. **The pull request to `main`** (#24, opened 2026-12-01): review and merge. CI has passed; nobody has reviewed it yet, and the Qodo bot's reviews are paused (inactive subscription).
2. **`pattern` and the expected body.** `pattern` removes a field from the response only; `semantic`, `ignore` and `assert` remove it from both sides. The docs said "both sides" until 2026-12-01, here and on `main`. They now describe the code.
   - Recommended: change the code before the release, so `pattern` also removes from the expected body **the paths it found in the response**. Only tests that fail today would change result. It needs unit tests, a CHANGELOG note and the docs reverted to "both sides".
   - Or keep it as documented.
3. **The version.** The CHANGELOG's `[Unreleased]` section holds a breaking note for consumers and several behaviour changes, so 4.0.0 is the recommendation. A `v*` tag publishes to NuGet; nothing has been tagged.
4. **Vulnerability warnings the library passes to consumers:** `Scriban.Signed` 7.2.0 and `Microsoft.AspNetCore.WebUtilities` 2.3.0 (both moderate), both pulled in by `WireMock.Net` 2.8.0, which `main` references too. Upgrading WireMock needs care: the fault behaviour was built and probed against 2.8.0.

## Open questions (none blocks a merge)

- A name repeated inside a test's `vars` is not detected (the file format keeps the last); documented, not enforced.
- A scalar string body (`body: "{{x}}"`) is not variable-injected; only objects and arrays are walked.
- `BaseTest.Log(string)` has no caller inside the library: a hook for consumers, or dead code?
- Learning candidates are listed in `must-have-run-ledger.md`; nothing was written to the learnings file without your approval.
- The calls made while you were away are in `decisions-for-review.md`, each with "Review if".

## For later

### Testing (agreed to return to separately, with Stryker.NET)

The measurements below were taken on 2026-11-24; `src/` and these tests have not changed since.

| Item | What is missing |
|---|---|
| Surviving mutation, `VariableInjector.cs:215` | a test that declares its own `x` and references `{{Other.x}}` must still get the other test's value |
| Surviving mutation, `BodyPresence.cs:116` | a body of exactly 200 characters shows no ellipsis |
| Surviving mutation, `ResponseVerifier.cs:60` | the same boundary at 300 characters |
| Public surface with no unit test | `ReadJsonResponse` (in the docs, no caller or test); the 6-parameter `BaseTest` constructor (nothing calls it); the default `IAuthTokenProvider.HeaderKey()` |
| Other unit gaps | 73 lines in 21 files, mostly failure messages and argument errors; 120 more are reached only by the example suites |

A first unit-test health skill with hand-made tools was built and removed. A copy is in `tmp/removed/` on the machine where it was made (git-ignored: copy it out if you want to keep it).

### Pending examples (reasons in `tools/capabilities.yaml`)

| Capability | What unblocks it |
|---|---|
| `verify.headers`, `mock.request-headers` | the sample service sends a fixed request header to its dependency |
| `auth.bearer`, `auth.api-key` | a suite environment that runs with that auth and an example that sees the header |
| `auth.scope` | the OAuth2 token stub in `TestSuiteFixture.cs` checks the request |
| `startup.readiness-http` | a suite probes over HTTP |

### Skills

- The shipped skills cover the new features unevenly: relaxed matching (`matcher.mode`, `subset`, `arrayOrder`) is never mentioned; `teardown`, suite hooks and `retry` appear only in `confit-integration-tests`, mock `verify` and `responses` only in `confit-component-tests`. They can read `doc/` and `example/`, so nothing is wrong, only unadvertised.
- Run the 11 eval cases once and tune the descriptions.
- `confit-release` is an idea, not built.
- `check-docs.py` does not compare quoted messages with the source (a stale quote passed it once).
- When the pending list is empty, `make examples.check --strict` and `make docs.check` could join CI.

### Other

- WireMock response templating is deferred (`deferred-must-haves.md`).
- `origin` still points at the repository's old address; GitHub redirects it.
- GitHub reported 28 Dependabot alerts on the default branch at the last push.
- The example projects warn about `System.Security.Cryptography.Pkcs` and `SQLitePCLRaw` advisories.

## Check it again

```bash
bash .lattice/scripts/run-verification.sh .lattice/verification.yaml   # the full gate
make docs.check examples.check                                         # docs and example coverage
make capabilities                                                      # every capability and where it is shown
```
