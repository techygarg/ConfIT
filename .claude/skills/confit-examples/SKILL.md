---
name: confit-examples
description: Keep ConfIT's example suites complete and honest. Checks every capability against the component, integration and AppLauncher suites using the capability manifest (tools/capabilities.yaml) and the names in src/, builds the missing examples, proves each one fails when its feature breaks, and keeps the manifest current. Use whenever the user asks whether every DSL feature is demonstrated, what is missing from the examples, to add or fix an example, to cover a new matcher, operator, generator, setting, syntax or behaviour, when an example passes without the feature it claims to show, or when confit-docs or confit-feature hands over a request. Trigger on short requests too, such as "add an example for this", "is this covered in the component tests", "example coverage", "the examples are missing X". Maintainer-only skill for the ConfIT repository.
---

# confit-examples

The example suites do two jobs: they are CI's end-to-end regression gate, and they are what the documentation links to as a "Live example". A capability with no example is invisible to both. This skill makes sure each capability has an example where the repository's rules say one belongs, builds the missing ones, and proves each one.

Two phases with a gate between them. **Audit** ends in a written report and stops. **Build** acts only on what the user approved.

## What it checks against

Three layers, each kept in one place, so the check never depends on someone remembering to read the code:

1. **Names found in `src/`** (a DSL key, matcher, operator, generator, fault, config key). The tool scans for them; nothing is listed by hand.
2. **`tools/capabilities.yaml`**, for what has no name in the code: a syntax (`a__b`), a behaviour (teardown always runs), a key too common to search for (`min`), a way of configuring something (`auth: type: bearer`). Each entry says where an example must show it (`where`) and what the example must contain (`marker`, or `config` for `suite.config.yaml`). The file's header documents the fields.
3. **The suites themselves.** A name or marker counts only in **executable text**: a mention in a comment shows nothing.

```bash
make examples.check      # gaps, pending (known, with a reason), manifest errors; the tools' tests run first
make capabilities        # every capability and the suites that show it (the whole picture)
python3 tools/example-coverage.py --format json
```

A capability is **ok**, a **gap** (an example is missing), **pending** (a known gap with a reason in the manifest) or **waived** (a passing example cannot show it; the reason is in the manifest). Pending and waived never fail a run. A broken manifest entry, or an exception for a name that no longer exists, does.

## The write boundary (a hard rail)

| May change | Never |
|---|---|
| New example files and added lines in the three example projects: `TestCase/**`, `Hooks/*.yaml`, `suite.config.yaml` | an existing example's expectation (a line may be added, never removed or edited) |
| The component and AppLauncher `.csproj`: **added** `<None Update>` lines (and XML comments) to register a new file | any other build-file change |
| `example/User.Api/Controller/**`: **additive** routes, only after the user approves that route in the report | `src/`, `test/`, the other `tools/` files, docs, the website, CI, `.lattice/`, `CLAUDE.md`, `skills/`; any C# test class or fixture; any existing route, response or service code |
| `tools/capabilities.yaml`: entries, markers, `pending` and `waive` | |

Enforced, not trusted: `python3 tools/check-boundary.py --profile examples snapshot` before the build phase and `... check` before reporting (`--allow-service` only once a route is approved). If it prints `OUTSIDE`, revert that file and re-check. What cannot be done inside the boundary (a library change, a C# fixture, a change to existing service code) is **blocked**: report it with the exact change a maintainer would make, and carry on.

## Phase 1: Audit

1. **Run `make examples.check`**, and read `tmp/handoff/example-requests.md` if `confit-docs` or `confit-feature` left one. Do not re-derive what the tool proved.
2. **Judge each result.** A *gap*: propose the example (file in each suite, tests, endpoint, what it asserts). A *pending* entry: can it be built now with existing endpoints (`references/sample-service.md`), or does it need a service or library change? A *waived* one: does the reason still hold?
3. **Keep the manifest complete.** The tool can only judge what is listed, and the promises it cannot see are the ones that go missing. Read the DSL notes in `CLAUDE.md`, the `[Unreleased]` section of `CHANGELOG.md` and the syntax sections of the docs, and ask of each promise a user could rely on: is it a name in `src/`, or does an entry cover it, or would nothing notice if it broke? Propose entries for the last kind.
4. **Check health, not only presence.** A marker proves the syntax is used in a test, not that the test fails when the feature breaks. Spot-check two or three examples with a red proof, and compare twin files across suites for tests only one has. Report findings; fixing one means adding a stronger test beside it, never editing the old one.
5. **Write the report** (`references/report-format.md`) to `tmp/examples-audit/coverage-report.md` and **stop**: ask which to build and which routes are approved.

## Phase 2: Build

Take the boundary snapshot first. Then, per approved item:

1. **Add the approved route** if one is needed, and run the suites to show every existing example still passes.
2. **Write the example** to `references/example-rules.md`: placement, numbering, header comment, tags, block-style YAML, registration, a twin in each suite that needs one.
3. **Update the manifest**: replace `pending` with the `marker` or `config` the example now satisfies, or add the entry for a new capability. Make the marker specific enough that taking the example away makes the check fail.
4. **Prove it**: the make targets (`component`, `component.applauncher`, `integration`, `skills`) with counts only growing, `make examples.check` showing the gap gone, and a **red proof**: break what the example demonstrates, watch the right test fail, restore.
5. **Check the boundary** and report: examples built (files, tests, counts, the red proof), routes added, blocked items with the change they need, and a line for `confit-docs` to link them. Leave changes uncommitted unless asked.

## Rules, and why

- **An example must bite.** One that passes without the capability documents nothing and guards nothing; show it fail first.
- **Only passing examples.** The suites are CI gates. Failure paths and messages are proven in the unit-test pipeline harness; record them in the manifest as `waive`.
- **Never weaken or bend an example** (a pattern that always matches, a matcher on the wrong field). If it cannot pass, the capability misbehaves: stop and report it with the failing output.
- **Counts only grow.** A build that lowers a suite's test count has deleted something.
- **Prove "no endpoint returns this" before saying it.** List the routes and read the models, including the echo routes. A claim from memory has been wrong here before.
- **Local first.** Nothing is wired into CI or the verification gate unless asked.
- **State what you could not verify**, such as a suite you did not run.

## Reference files

| Read | When |
|---|---|
| `references/example-rules.md` | Writing an example: placement, naming, header comment, tags, registration, proofs |
| `references/sample-service.md` | An example needs a response shape no endpoint has |
| `references/report-format.md` | Writing the coverage report; reading a request from `confit-docs` or `confit-feature` |
