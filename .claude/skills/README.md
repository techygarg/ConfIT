# Maintainer skills

This folder holds the skills that maintain the ConfIT repository itself. They are for the people who work on the library, not for people who use it, and they are **not shipped**: the plugin manifests (`.claude-plugin/`, `.codex-plugin/`) name `./skills/`, and the NuGet package holds only the library.

Do not confuse them with `skills/` at the repository root. Those three (`confit-suite-setup`, `confit-component-tests`, `confit-integration-tests`) help consumers write ConfIT suites and are described in [doc/ai-skills.md](../../doc/ai-skills.md).

Written 2026-11-24, after the must-have roadmap run. Update it whenever a skill is added, removed or changes what it may write; `make docs.check` fails if a skill has no section here.

## At a glance

| Skill | Keeps true | Writes | Proof it stayed in bounds | Helper script |
|---|---|---|---|---|
| [`confit-docs`](#confit-docs) | the documentation matches the code, the examples and the CHANGELOG | `doc/**`, `README.md`, the site sidebar and homepage cards | `check-boundary.py --profile docs` | `make docs.check` |
| [`confit-examples`](#confit-examples) | every capability has a passing example where the repository's rules say one belongs | the example suites, and a sample-service route only when you approve that route | `check-boundary.py --profile examples` | `make examples.check` |
| [`confit-feature`](#confit-feature) | a change reaches every place it must: planned up front, checked against the diff at the end | scratch under `tmp/feature/`; the edits go through Lattice, `confit-examples` and `confit-docs`, each under its own rail | the footprint check (a shell snippet in its reference) and the verification gate | none; `make docs.check` and `make examples.check` after |

`confit-docs` and `confit-examples` share one shape: **audit, write a report, stop, build only what you approve, prove it**. `confit-feature` sits above them: **plan the footprint, stop, build, hand over, check the diff**.

## Why they exist

**Documentation rots in a specific way.** The code gains a capability and one reference page gains a paragraph; the README, the NuGet readme, the failure page, the filtering page and the upgrade notes stay as they were. After the 14 must-have features landed on `feat/must-have-roadmap`, the first audit found 19 gaps (4 High, 11 Medium, 4 Low). They included a NuGet readme that still said two agent skills, no upgrade page for the CHANGELOG's compatibility notes, the overridable `BaseTest` members undocumented, and no guides for rerunnable suites or asynchronous work. `confit-docs` is the one place that defines what "documented" means and how a gap is found and closed, so two sessions weeks apart do the same job the same way.

**The examples are two things at once.** They are CI's end-to-end regression gate, and they are what the docs link to as a "Live example". A capability with no example is invisible to both: a regression goes unnoticed and the docs have nothing real to show. The first coverage run listed 5 of 91 capabilities without an example where one belongs; the first build closed all 5. `confit-examples` keeps that count at zero.

**A feature is never one file.** The 14 must-have features each touched between 17 and 37 files. The core ones were touched nearly every time (unit tests 13 of 14, the pipeline 12, an example 11, the CHANGELOG and `CLAUDE.md` 14). The edges were not: the NuGet readme 0 of 14, the website 0, the root README 1, and the filtering, `depends:` and AppLauncher pages 0. The docs audit and the examples audit later found those same places stale or missing. `confit-feature` writes the footprint before the code and checks the diff against it at the end, so the edges get a decision instead of an accident.

**Why separate skills and not one.** Each has a different job and a different right to change things, and the boundary is the point:

- The docs skill must never change code or examples. An early docs run added a sample-service endpoint and moved a setting to make an example possible. Both were reverted, and the rule became a mechanical guard rather than a promise.
- The examples skill may change the example suites, and, with your approval for that route, add a route to the sample service. It must never edit an existing expectation or touch the library, the docs or the unit tests.
- Splitting them lets each have its own report, its own proofs and its own evals. The docs skill asks for an example; it does not write one.

**Why scripts and skills.** What can be proven mechanically (broken links, an undocumented key, a capability no example uses, a file changed outside the boundary) is a script with tests, so it runs the same way every time and costs no judgment. What needs reading (is the explanation good, does the example really need the feature, which page owns the idea) is the skill's job.

**Why report first.** A change to a page or an example is cheap to propose and expensive to undo in review. The audit ends in a written report you can read, correct and approve; nothing is edited before that.

## How they work together

```mermaid
flowchart LR
    code["src/ + CHANGELOG<br/>(names, changes)"] --> docs["confit-docs"]
    code --> ex["confit-examples"]
    man["tools/capabilities.yaml<br/>(promises with no name)"] --> docs
    man --> ex
    feat -- "adds an entry" --> man
    docs -- "tmp/handoff/example-requests.md<br/>(a capability has no example)" --> ex
    ex -- "tmp/handoff/examples-built.md<br/>(link these)" --> docs
    docs --> pages["doc/ README site"]
    ex --> suites["example/ suites"]
    feat["confit-feature"] --> ex
    feat --> docs
```

The hand-off files are plain Markdown under `tmp/handoff/`. `tmp/` is git-ignored scratch, so copy a report out of it if you want to keep it.

A typical order after finishing a feature: add the example the repository's rules require (`CLAUDE.md`, "Keeping Examples in Sync"), run `confit-examples` to see whether anything is still uncovered, then `confit-docs` to document what you built, linking the new examples.

## The capability manifest

**The problem it solves.** ConfIT promises three kinds of things. *Names* (a DSL key, a matcher, an operator, a fault) can be found by reading `src/`, and the tools do that. *Syntax* (`a__b` for a nested field, `*` for every array element) and *behaviours* (teardown steps always run) have no name in the code, and some keys are too common to search for (`min`, `scope`). A scan can never find the last two kinds, and they were exactly where the audits kept finding gaps. [`tools/capabilities.yaml`](../../tools/capabilities.yaml) lists them.

**Three layers, each in one place, nothing duplicated:**

| Layer | Holds | Kept up to date by |
|---|---|---|
| names in `src/` | every key, matcher, operator, generator, fault and config key | the scan: nothing to maintain; a new name with no example shows up as a gap |
| `tools/capabilities.yaml` | the promises with no name, each with `where`, a `marker`, and the `doc` page that must explain it; plus the exceptions (`waive`, `pending`) | whoever adds or changes a capability, through `confit-feature` |
| the example suites | the evidence: a `marker` or a name must appear in **executable text**, never a comment | `confit-examples` |

**One entry** (the file's header documents every field):

```yaml
path.wildcard:
  kind: syntax
  means: 'a literal * segment (errors__*__code) matches every element of an array, whatever its length'
  where: [component, integration]      # the suites that must show it
  marker: '__\*__'                      # what a test there must contain
  doc: matchers-and-patterns.md        # the page that must explain it
  docmark: '*'                         # and say this
```

**What reads it.** `make examples.check` (a gap per suite that lacks the marker; `pending` and `waive` are reported, never failed), `make docs.check` (the `doc` page must exist and mention the `docmark`), `make capabilities` (the whole picture: every capability, from `src/` and from the manifest, with the suites that show it).

**Why markers, not test names or tags.** A marker says what a test must *contain*, so renaming or moving a test cannot break the link, deleting the example removes the evidence by itself, and no example file needs editing. It proves the syntax is exercised in an executable test; it does not prove the test fails when the feature breaks. That is the red proof `confit-examples` performs when it builds an example.

**What keeps it honest.** The check runs in both directions: a name in `src/` with no example is a gap, and a manifest exception for a name that no longer exists, or a `covers` that names nothing, is an error. `pending` is the honest backlog (a known gap with its reason) and `waive` the permanent exception (a failure path that cannot be a passing example). The guard lets `confit-docs` edit an entry's `doc` and `docmark` and `confit-examples` its `marker`, `config`, `pending` and `waive`, and nothing else in `tools/`.

**To add a capability:** if it has a name in `src/`, nothing: the scan finds it. If it is a syntax or a behaviour, add an entry (the `confit-feature` footprint has a line for it). If a name is too common to search for, add an entry with `covers`.

## confit-docs

**Job.** Audit and update `doc/`, the README, the NuGet readme, `website/sidebars.js` and the homepage cards so they match the code and the example suites.

**When to use it.** After finishing a feature ("document what we just built"), before a release ("audit the docs"), or when something may have drifted. Ask in plain words, for example:

- "audit the docs and tell me what's missing"
- "document what we just built since main"
- "is anything undocumented?" / "prepare the docs for release"
- once a report exists: "go ahead with D-001 to D-012"

**What it does.**

1. **Audit.** Runs `make docs.check` (including the manifest's `doc` and `docmark` checks), builds the feature map from the example suites, walks each capability through the questions in `references/feature-checklist.md`, checks every quoted failure message against `src/` and `test/`, and writes `tmp/docs-audit/gap-report.md`. It then stops and asks which gaps to apply. Gaps are classified G1 to G11 (surface, orphan, undemonstrated, entry point, cross-cutting, missing page, upgrade, drift, broken reference, structure, quality) and ranked High, Medium or Low.
2. **Update.** Acts only on approved gaps. A broken link, a wrong count, a missing README or sidebar row and a corrected quote are mechanical and need no approval. Creating, moving, splitting or deleting a page, rewriting what a section claims and changing the homepage cards need your approval.

**Where the truth comes from, in order.** The capability list (names in `src/ConfIT/`, and [the manifest](#the-capability-manifest) for what has no name), the example suites (they show what the library demonstrably does), `CHANGELOG.md` `[Unreleased]` (what changed for existing users), then the docs themselves.

**What it writes.** `doc/**`, `README.md`, `website/sidebars.js`, the homepage cards in `website/src/components/HomepageFeatures/`, the `doc` and `docmark` of manifest entries, and scratch under `tmp/`. Nothing else; in particular nothing under `example/`, `src/`, `test/` or the rest of `tools/`.

**What it hands over.** A capability with no example becomes a request in `tmp/handoff/example-requests.md` for `confit-examples`. The docs skill links nothing that does not exist.

**Files.** `SKILL.md` (the workflow and the boundary) and `references/`: `gap-taxonomy.md` (kinds, severities, the report format), `feature-checklist.md`, `page-ownership.md` (which page owns which concept), `page-templates.md`, `writing-standards.md`, `entry-points.md`. Four eval cases in `evals/`.

## confit-examples

**Job.** Make sure each capability has a passing example in each suite where the repository's rules say one belongs, and build the ones that are missing.

**The rules it applies** (the same ones as `CLAUDE.md`, "Keeping Examples in Sync", used by the tool for names found in `src/`; each [manifest](#the-capability-manifest) entry states its own `where`):

| The capability | Needs an example in |
|---|---|
| a response, matcher, variable, ordering or lifecycle feature | the component suite and the integration suite |
| a mock feature (stubs, `verify`, `strict`, faults, `responses`) | the component suite and the AppLauncher suite (integration has no mocks by design) |
| a command-mode startup key (`command`, `env`, `readiness`, ...) | the AppLauncher suite |
| any other `suite.config.yaml` key | at least one suite |

**When to use it.** After adding a DSL feature, when you ask "is everything covered in the component and integration tests?", when an example passes without the feature it claims to show, or when `confit-docs` leaves a request. For example:

- "is every DSL feature demonstrated in all three suites?"
- "add an example for the new matcher"
- "example coverage" / "what's missing in the component tests?"

**What it does.**

1. **Audit.** Runs `make examples.check` (gaps, pending items with their reasons, manifest errors), judges each by opening the examples and the sample service (can existing endpoints show it? if not, is a small additive route enough, or does it need the library or a service change?), keeps the manifest complete by reading the DSL notes and the CHANGELOG for promises nothing would notice breaking, spot-checks that examples bite, and writes `tmp/examples-audit/coverage-report.md`. It stops there.
2. **Build.** Takes a boundary snapshot, adds an approved route first and shows every existing example still passes, then writes the example (a header comment naming the capability, block-style YAML, tags, registration, a twin in each suite that needs one). It proves it with the make targets, and with a **red proof**: break what the example demonstrates, watch it fail, restore it. It re-runs the coverage tool, checks the boundary, and reports. It also writes `tmp/handoff/examples-built.md` so `confit-docs` can link what was built.

**What it may write.** New example files and added lines in the three example projects (`TestCase/**`, `Hooks/*.yaml`, `suite.config.yaml`), added `<None Update>` lines (and XML comments) in the component and AppLauncher `.csproj`, and a new route in `example/User.Api/Controller/` only after you approve that specific route. Never an existing expectation, never the library, the unit tests, the docs or the tools. It also edits the `marker`, `config`, `pending` and `waive` of entries in `tools/capabilities.yaml`.

**Files.** `SKILL.md` and `references/`: `example-rules.md` (placement, naming, tags, registration, proofs), `sample-service.md` (when a route is justified and how to ask), `report-format.md` (the report and the hand-off files). Three eval cases in `evals/`.

## confit-feature

**Job.** Carry a ConfIT change (a new key, matcher, operator, generator, fault or config setting; a behaviour change; a new extension point; a packaging change) from idea to done, with the list of everything it must touch written first and checked at the end.

**When to use it.** Before starting a capability, when you ask "what else do I need to touch", or when you think a feature is finished. For example:

- "add a matcher for X" / "new DSL key `maxBodyBytes`"
- "we changed how retry works, what has to change with it?"
- "is this feature done?" / "wrap it up"

**What it does.**

1. **Plans.** Classifies the change (A new key or value, B behaviour change, C extension point, D packaging), writes `tmp/feature/<id>/footprint.md` with one line per touchpoint marked DO or N/A (N/A only with a reason from a short allowed list), adds the existing capabilities the change meets, notes whether it needs an upgrade entry, and stops for approval.
2. **Specifies, designs, builds.** The spec and context doc under `.lattice/` (with Lattice installed: `requirement-forge`, `design-blueprint`, `code-forge`), then code inside-out along the pipeline with unit tests and a pipeline-harness negative path.
3. **Hands over, in order.** Examples to `confit-examples`, the checks that read the code (`make skills`), the shipped skills' references, documentation to `confit-docs`, then the CHANGELOG and `CLAUDE.md`.
4. **Closes.** The footprint check over the diff, `make docs.check`, `make examples.check`, the verification gate and a review. One commit per feature, only when you ask.

**What it may write.** It has no write boundary of its own: the edits it coordinates are made through Lattice, `confit-examples` and `confit-docs`, each under its own rail, and its scratch is `tmp/feature/`. It never tags, pushes, publishes or chooses a version, and it reports learning candidates instead of writing them.

**Files.** `SKILL.md` and `references/`: `touchpoints.md` (the measured table of what the 14 features touched, what each class of change owes, the allowed N/A reasons) and `definition-of-done.md` (the ordered checklist with a proof for each step, the footprint check as a shell snippet, the commit and the report). Three eval cases in `evals/`.

## The tools

Each skill runs scripts in `tools/` before it reads anything. Each script has its own tests (`python3 tools/test_<name>.py`), and the make targets run those tests first.

| Script | What it does | Run it |
|---|---|---|
| `tools/check-docs.py` | docs against code: broken links and anchors, undocumented surface, entry points (sidebar, README, skill counts), CHANGELOG notes with no upgrade entry, page length, examples nobody links, a manifest entry whose `doc` page is missing or silent (`manifest`), a skill with no section here (`skill-index`). Errors fail, warnings are likely gaps. `--map` prints the feature map, `--only a,b` runs some checks, `--format json` | `make docs.check` |
| `tools/example-coverage.py` | which capability each suite demonstrates and which are missing, from the names in `src/` and from the manifest; a name in a comment does not count. `--matrix` lists every capability against the three suites, `--strict` exits 1 on any gap, `--format json` | `make examples.check`, `make capabilities` |
| `tools/capabilities.py` and `tools/capabilities.yaml` | the manifest parser and checks, and the manifest itself (shared by the two tools above; its own tests are `tools/test_capabilities.py`) | read through the two make targets |
| `tools/check-boundary.py` | proves a skill stayed inside its write boundary (see below) | `python3 tools/check-boundary.py --profile docs\|examples snapshot` then `check` |

These are separate from the checks the consumer skills use (`tools/check-testcases.py`, `tools/verify-suite.sh`), which `make skills` runs against the example suites. None of the maintainer checks are part of `make ci` or the verification gate; they are local tools.

## The boundary guard

`check-boundary.py` takes a snapshot of the working tree before a skill edits anything, and `check` afterwards fails when:

- a file outside the skill's profile changed;
- a line was removed or edited in a file that may only grow (example files, `suite.config.yaml`, a registration block, a sample-service controller);
- a commit was made during the run (the skills leave changes uncommitted).

| Profile | Free to change | May only grow | Needs `--allow-service` |
|---|---|---|---|
| `docs` | `doc/**`, `README.md`, `website/sidebars.js`, the homepage cards, `tools/capabilities.yaml` | | |
| `examples` | `tools/capabilities.yaml` | the three example projects' `TestCase/**`, `Hooks/*.yaml`, `suite.config.yaml`; the component and AppLauncher `.csproj` registration lines | additive routes in `example/User.Api/Controller/**` |

`tmp/**` is always allowed. The guard reads git, so it does not see git-ignored files, and it checks files and lines, not intent. If `check` prints `OUTSIDE`, revert the file (`git checkout -- <file>`, or delete a file the run created) and check again; never leave a violation to fix later.

## What every maintainer skill follows

- **Audit, report, stop.** No change before you have read the report and approved items.
- **The boundary is enforced, not promised.** Snapshot before, check after, verdict in the report.
- **Never from memory.** Quote messages verbatim from `src/` or `test/`; take examples only from `example/`; prove a claim like "no endpoint returns this" before making it. (One such claim was wrong in the first examples audit: `GET /api/auth/verify` returns an empty string when no `Authorization` header is sent, so `isEmpty` was not blocked.)
- **Never weaken a test to make it pass.** A failing example is a possible bug: stop and report it with the output.
- **Local first.** Nothing is wired into CI or the verification gate unless you ask.
- **Say what was not verified.** If the site was not built or a suite was not run, the report says so.
- **Leave changes uncommitted** unless you ask for a commit.

## Adding or changing a skill

1. **Decide the boundary first.** What may it write, and what never? Add a profile to `PROFILES` in `tools/check-boundary.py` and tests in `tools/test_check_boundary.py`.
2. **Keep facts out of the skill text.** A fact the skill needs (what exists, where it must be shown, which page explains it) belongs in a tool or in `tools/capabilities.yaml`, where a check keeps it true; the skill holds judgment and workflow. A deterministic check goes in `tools/` with tests and a local make target. Text that lists names or counts will rot; a tool that reads them will not.
3. **Write `SKILL.md`** with a front-matter `name` and a description that says when to trigger, including short phrasings. Keep the body short and move detail into `references/`.
4. **Write evals** under `evals/<case>/` (`case.yaml`, `prompt.md`, `graders/`), one behaviour per case, including one that proves it stays in bounds.
5. **Add a section here** with a heading that names the skill (`make docs.check` errors until you do), and a pointer in `CLAUDE.md`.
6. **Run** `make docs.check`, `make examples.check`, and each script's tests.

## Status and limits

- **Evals.** Eleven cases are written (four each for `confit-docs` and `confit-examples`, three for `confit-feature`), each checked against the format `claude plugin eval` reads, and each describes behaviour that stays true as the repository changes (none names a gap that has since been closed). None has been run: the one inline run, of the docs full audit, was of an older version of that case. Nothing has been run through a runner or viewer, and the skill descriptions have not been tuned for triggering.
- **A marker or name proves presence, not that the test bites.** The tool shows the capability is exercised in executable text; the red proof and the skill's judgment show the test fails when it breaks.
- **The manifest is only as complete as its reading.** The tool checks both directions for names, but a promise with no name and no entry is invisible to it, which is why the examples audit asks the skill to read the DSL notes and the CHANGELOG for them.
- **Markers are regexes.** A loose one credits an example that does not really show the capability; keep them specific, and review them like code.
- **`check-docs.py` cannot judge an explanation.** It finds the missing mention, not the unclear sentence.
- **Paths are this repository's.** The profiles and the suite names are written for the current layout.
- **Three pages are over 500 lines** (`matchers-and-patterns.md`, `suite-setup.md`, `test-file-format.md`); the docs checker warns, and splitting them was deliberately skipped.

## Ideas, not built

Candidates from the same session, each with its own boundary if it is ever built:

- **`confit-test-health`** (deferred on purpose): a unit-test steward for redundant, flaky and weak tests. A first version with hand-made tools was built and removed: mutation testing is better done with Stryker.NET than with a custom operator-flip tool, so this waits for that integration. Evidence it is worth doing: the unit-test audit (13 redundant tests found) and one live finding, a path-agnostic `ignore` in `ResultMatcher` that survived the whole suite and is now covered by three tests.
- **`confit-release`**: the gate, the pack check and upgrade notes before a release. It would propose and never tag or push.
