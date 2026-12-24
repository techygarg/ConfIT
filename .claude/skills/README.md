# Maintainer skills

This folder holds the skills that maintain the ConfIT repository itself. They are for the people who work on the library, not for people who use it, and they are **not shipped**: the plugin manifests (`.claude-plugin/`, `.codex-plugin/`) name `./skills/`, and the NuGet package holds only the library.

Do not confuse them with `skills/` at the repository root. Those three (`confit-suite-setup`, `confit-component-tests`, `confit-integration-tests`) help consumers write ConfIT suites and are described in [doc/ai-skills.md](../../doc/ai-skills.md).

Written 2026-11-24, after the must-have roadmap run; `confit-website` added 2026-12-18. Update it whenever a skill is added, removed or changes what it may write; `make docs.check` fails if a skill has no section here.

## At a glance

| Skill | Keeps true | Writes | Proof it stayed in bounds | Helper script |
|---|---|---|---|---|
| [`confit-docs`](#confit-docs) | the documentation matches the code, the examples and the CHANGELOG | `doc/**`, `README.md`, a page's id in the site sidebar | `git status` in its report | `make docs.check` |
| [`confit-examples`](#confit-examples) | every capability has a passing example where the repository's rules say one belongs | the example suites, and a sample-service route only when you approve that route | `git status` in its report | `make examples.check` |
| [`confit-website`](#confit-website) | the site builds, serves every page, says what the docs and the code say, matches what is deployed, and keeps getting better | `website/**` (config, sidebar, homepage, components, styles) and the checker | `git status` in its report | `make website.check` |
| [`confit-feature`](#confit-feature) | a change reaches every place it must: planned up front, checked against the diff at the end | scratch under `tmp/feature/`; the edits go through Lattice, `confit-examples` and `confit-docs`, each under its own rail | the footprint check (a shell snippet in its reference) and the verification gate | none; `make docs.check` and `make examples.check` after |

`confit-docs`, `confit-examples` and `confit-website` share one shape: **audit, write a report, stop, build only what you approve, prove it**. `confit-feature` sits above them: **plan the footprint, stop, build, hand over, check the diff**.

## Why they exist

**Documentation rots in a specific way.** The code gains a capability and one reference page gains a paragraph; the README, the NuGet readme, the failure page, the filtering page and the upgrade notes stay as they were. After the 14 must-have features landed on `feat/must-have-roadmap`, the first audit found 19 gaps (4 High, 11 Medium, 4 Low). They included a NuGet readme that still said two agent skills, no upgrade page for the CHANGELOG's compatibility notes, the overridable `BaseTest` members undocumented, and no guides for rerunnable suites or asynchronous work. `confit-docs` is the one place that defines what "documented" means and how a gap is found and closed, so two sessions weeks apart do the same job the same way.

**The examples are two things at once.** They are CI's end-to-end regression gate, and they are what the docs link to as a "Live example". A capability with no example is invisible to both: a regression goes unnoticed and the docs have nothing real to show. The first coverage run listed 5 of 91 capabilities without an example where one belongs; the first build closed all 5. `confit-examples` keeps that count at zero.

**A feature is never one file.** The 14 must-have features each touched between 17 and 37 files. The core ones were touched nearly every time (unit tests 13 of 14, the pipeline 12, an example 11, the CHANGELOG and `CLAUDE.md` 14). The edges were not: the NuGet readme 0 of 14, the website 0, the root README 1, and the filtering, `depends:` and AppLauncher pages 0. The docs audit and the examples audit later found those same places stale or missing. `confit-feature` writes the footprint before the code and checks the diff against it at the end, so the edges get a decision instead of an accident.

**Why separate skills and not one.** Each has a different job and a different right to change things, and the boundary is the point:

- The docs skill must never change code or examples. An early docs run added a sample-service endpoint and moved a setting to make an example possible. Both were reverted, and the rule became a hard boundary: each skill shows `git status` in its report, so a change outside it is seen before anything is committed.
- The examples skill may change the example suites, and, with your approval for that route, add a route to the sample service. It must never edit an existing expectation or touch the library, the docs or the unit tests.
- Splitting them lets each have its own report, its own proofs and its own evals. The docs skill asks for an example; it does not write one.

**Why scripts and skills.** What can be proven mechanically (broken links, an undocumented key, a capability no example uses) is a script with tests, so it runs the same way every time and costs no judgment. What needs reading (is the explanation good, does the example really need the feature, which page owns the idea) is the skill's job.

**Why report first.** A change to a page or an example is cheap to propose and expensive to undo in review. The audit ends in a written report you can read, correct and approve; nothing is edited before that.

## How they work together

```mermaid
flowchart LR
    code["src/ + CHANGELOG<br/>(names, changes)"] --> docs["confit-docs"]
    code --> ex["confit-examples"]
    gaps["confit-examples/references/known-gaps.md<br/>(no example yet, and why)"] --> ex
    feat -- "adds a row" --> gaps
    docs -- "tmp/handoff/example-requests.md<br/>(a capability has no example)" --> ex
    ex -- "tmp/handoff/examples-built.md<br/>(link these)" --> docs
    docs --> pages["doc/ README"]
    pages --> web["confit-website"]
    docs -- "tmp/handoff/website-requests.md<br/>(a card or hero no longer fits)" --> web
    web -- "tmp/handoff/docs-requests.md<br/>(the site needs a doc change)" --> docs
    web --> site["website/ (the built site)"]
    ex --> suites["example/ suites"]
    feat["confit-feature"] --> ex
    feat --> docs
    feat --> web
```

The hand-off files are plain Markdown under `tmp/handoff/`. `tmp/` is git-ignored scratch, so copy a report out of it if you want to keep it.

A typical order after finishing a feature: add the example the repository's rules require (`CLAUDE.md`, "Keeping Examples in Sync"), run `confit-examples` to see whether anything is still uncovered, then `confit-docs` to document what you built, linking the new examples, then `confit-website` to check the site that renders it (the hero and cards are the pitch, and the deploy is the last place a failure hides).

## Known gaps

The tools find every *name* in `src/` (a DSL key, a matcher, an operator, a fault) and check it against the docs and the example suites. What has no name, a *syntax* (`a__b`, `*` for every array element) or a *behaviour* (teardown steps always run), no scan can find, so the skills judge it by reading the DSL notes in `CLAUDE.md`, the CHANGELOG and the suites.

Some capabilities have no example on purpose: the sample service cannot produce what they need yet, or a passing example cannot show them (a failure path). [`confit-examples/references/known-gaps.md`](confit-examples/references/known-gaps.md) lists each with its reason, so a known gap is not rediscovered as new and one that becomes buildable is noticed. A name in `src/` that a passing example can never show is waived in `example-coverage.py` itself (`EXCEPTIONS`, kept to a handful).

An earlier version kept these promises in a 255-line manifest of regex markers that every feature had to update; it was removed because it cost more upkeep than the gaps it found.

## confit-docs

**Job.** Audit and update `doc/`, the README, the NuGet readme and the page ids in `website/sidebars.js` so they match the code and the example suites.

**When to use it.** After finishing a feature ("document what we just built"), before a release ("audit the docs"), or when something may have drifted. Ask in plain words, for example:

- "audit the docs and tell me what's missing"
- "document what we just built since main"
- "is anything undocumented?" / "prepare the docs for release"
- once a report exists: "go ahead with D-001 to D-012"

**What it does.**

1. **Audit.** Runs `make docs.check`, builds the feature map from the example suites, walks each capability through the questions in `references/feature-checklist.md`, checks every quoted failure message against `src/` and `test/`, and writes `tmp/docs-audit/gap-report.md`. It then stops and asks which gaps to apply. Gaps are classified G1 to G11 (surface, orphan, undemonstrated, entry point, cross-cutting, missing page, upgrade, drift, broken reference, structure, quality) and ranked High, Medium or Low.
2. **Update.** Acts only on approved gaps. A broken link, a wrong count, a missing README or sidebar row and a corrected quote are mechanical and need no approval. Creating, moving, splitting or deleting a page and rewriting what a section claims need your approval. A homepage card that no longer fits is handed to `confit-website`.

**Where the truth comes from, in order.** The capability list (names in `src/ConfIT/`, and the `CLAUDE.md` DSL notes for what has no name), the example suites (they show what the library demonstrably does), the unreleased section of `CHANGELOG.md` (what changed for existing users), then the docs themselves.

**What it writes.** `doc/**`, `README.md`, a page's id in `website/sidebars.js` (the rest of `website/` is `confit-website`'s), and scratch under `tmp/`. Nothing else; in particular nothing under `example/`, `src/`, `test/` or `tools/`.

**What it hands over.** A capability with no example becomes a request in `tmp/handoff/example-requests.md` for `confit-examples`. The docs skill links nothing that does not exist.

**Files.** `SKILL.md` (the workflow and the boundary) and `references/`: `gap-taxonomy.md` (kinds, severities, the report format), `feature-checklist.md`, `page-ownership.md` (which page owns which concept), `page-templates.md`, `writing-standards.md`, `entry-points.md`. Four eval cases in `evals/`.

## confit-examples

**Job.** Make sure each capability has a passing example in each suite where the repository's rules say one belongs, and build the ones that are missing.

**The rules it applies** (the same ones as `CLAUDE.md`, "Keeping Examples in Sync", used by the tool for names found in `src/`):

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

1. **Audit.** Runs `make examples.check` (the gaps) and reads [the known gaps](#known-gaps), judges each by opening the examples and the sample service (can existing endpoints show it? if not, is a small additive route enough, or does it need the library or a service change?), reads the DSL notes and the CHANGELOG for promises with no name that no example shows, spot-checks that examples bite, and writes `tmp/examples-audit/coverage-report.md`. It stops there.
2. **Build.** Adds an approved route first and shows every existing example still passes, then writes the example (a header comment naming the capability, block-style YAML, tags, registration, a twin in each suite that needs one). It proves it with the make targets, and with a **red proof**: break what the example demonstrates, watch it fail, restore it. It re-runs the coverage tool, shows `git status`, and reports. It also writes `tmp/handoff/examples-built.md` so `confit-docs` can link what was built.

**What it may write.** New example files and added lines in the three example projects (`TestCase/**`, `Hooks/*.yaml`, `suite.config.yaml`), added `<None Update>` lines (and XML comments) in the component and AppLauncher `.csproj`, and a new route in `example/User.Api/Controller/` only after you approve that specific route. Never an existing expectation, never the library, the unit tests, the docs or the tools. It also keeps `references/known-gaps.md` current.

**Files.** `SKILL.md` and `references/`: `example-rules.md` (placement, naming, tags, registration, proofs), `sample-service.md` (when a route is justified and how to ask), `report-format.md` (the report and the hand-off files), `known-gaps.md`. Four eval cases in `evals/`.

## confit-website

**Job.** Keep the website (`website/`, the Docusaurus site that publishes `doc/`) true, complete and good: it builds clean, every published page is routed and searchable, links into the repository land on files that exist, the hero, homepage cards, sidebar categories and footer say what the docs and the code say, the live site is what `main` holds, and look for ways to make it better.

**Why a skill of its own.** `confit-docs` keeps the *text* true. The site is what a reader sees after the text, the sidebar, the config, a link-rewriting plugin and a build have all had their say, and any of them can drift while `doc/` stays right: a page the sidebar forgot, a repository link rewritten to a file that was moved (the build prints a warning and carries on), a homepage card that undersells the library, a deploy that failed so the live site is a release behind. The first run of its checker found a homepage `<title>` that was only the site name and an image no page uses. The website was touched by 0 of the 14 must-have features; this skill is what gives it a turn.

**When to use it.** After a feature, a docs change, a release, or a Dependabot bump that touched `website/`, or when you just want to know the site is right. For example:

- "sync web" / "sync the website"
- "does the site show the right data?" / "is the site up to date?"
- "is the live site current?" (the live check only)
- "make the homepage better" (it proposes; you approve)
- once a report exists: "go ahead with W-001 to W-004"

**What it does.**

1. **Audit.** Runs `make website.check` (add `ARGS=--live` for a full audit): builds the site and checks it, with the build, routes, search, repository links, images, numeric claims and page heads proven by script, and with `--live` the last Deploy Docs run and the deployed sitemap against the local build. Then it reads what a script cannot judge, on the *built* pages: the hero and the cards against the capability map, the category descriptions against their pages, the footer, the story page's facts, and the opportunities (findability, first impression, navigation, reading experience, accessibility, trust, maintenance, performance), each with evidence and a cost. It writes `tmp/website-audit/report.md` and stops.
2. **Update.** Acts only on approved findings. A dead link target, a wrong count, a sidebar id that names no page and a missing `alt` are mechanical. The hero, the cards, the story page, the categories and anything visual need your approval. It rebuilds, reads the built page, re-runs the checker, and says what it looked at.

**What it may write.** `website/**` (except `package.json` and the lock file, which Dependabot owns), the checker and its tests, and scratch under `tmp/`. Never `doc/`, the README, `src/`, `test/`, `example/`, the Makefile or CI. When the doc is wrong it writes a request for `confit-docs` in `tmp/handoff/docs-requests.md`; a doc change that the site needs is not made here.

**Files.** `SKILL.md`, `references/` (`site-anatomy.md`: each surface, its source of truth and what a change makes you re-read; `audit-checklist.md`: the judgment questions and the opportunity lenses; `report-format.md`), the checker `.claude/skills/tools/check-website.py` with `test_check_website.py`, and three eval cases in `evals/`.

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

The maintainer skills' scripts live in [`.claude/skills/tools/`](tools), beside the skills, so `tools/` at the root holds only what users and CI run. Each script has its own tests (`python3 .claude/skills/tools/test_<name>.py`), and the make targets run those tests first.

| Script | What it does | Run it |
|---|---|---|
| `check-docs.py` | docs against code: broken links and anchors, undocumented surface, entry points (sidebar, README, skill counts), CHANGELOG notes with no upgrade entry, page length, examples nobody links, a skill with no section here (`skill-index`). Errors fail, warnings are likely gaps. `--map` prints the feature map, `--only a,b` runs some checks, `--format json` | `make docs.check` |
| `check-website.py` | the site: builds it, then checks routes, search, the sidebar, links into the repository, images, numeric claims and page heads; `--live` also compares the deployed site. Errors fail, warnings are likely improvements. `--inventory` lists the pages | `make website.check` |
| `example-coverage.py` | which name from `src/` each suite demonstrates and which are missing; a name in a comment does not count. `--matrix` lists every capability against the three suites, `--strict` exits 1 on any gap, `--format json` | `make examples.check`, `make capabilities` |

These are separate from the checks the consumer skills use (`tools/check-testcases.py`, `tools/verify-suite.sh`), which `make skills` runs against the example suites. None of the maintainer checks are part of `make ci` or the verification gate; they are local tools.

## What every maintainer skill follows

- **Audit, report, stop.** No change before you have read the report and approved items.
- **The boundary is shown, not promised.** `git status` and `git diff --stat` go in the report; anything outside the boundary is reverted before reporting.
- **Never from memory.** Quote messages verbatim from `src/` or `test/`; take examples only from `example/`; prove a claim like "no endpoint returns this" before making it. (One such claim was wrong in the first examples audit: `GET /api/auth/verify` returns an empty string when no `Authorization` header is sent, so `isEmpty` was not blocked.)
- **Never weaken a test to make it pass.** A failing example is a possible bug: stop and report it with the output.
- **Local first.** Nothing is wired into CI or the verification gate unless you ask.
- **Say what was not verified.** If the site was not built or a suite was not run, the report says so.
- **Leave changes uncommitted** unless you ask for a commit.

## Adding or changing a skill

1. **Decide the boundary first.** What may it write, and what never? Write it as a table in `SKILL.md`.
2. **Keep facts out of the skill text.** A fact the skill needs (what exists, where it must be shown, which page explains it) belongs in a tool, where a check keeps it true; the skill holds judgment and workflow. A deterministic check goes in `.claude/skills/tools/` with tests and a local make target. Text that lists names or counts will rot; a tool that reads them will not.
3. **Write `SKILL.md`** with a front-matter `name` and a description that says when to trigger, including short phrasings. Keep the body short and move detail into `references/`.
4. **Write evals** under `evals/<case>/` (`case.yaml`, `prompt.md`, `graders/`), one behaviour per case, including one that proves it stays in bounds.
5. **Add a section here** with a heading that names the skill (`make docs.check` errors until you do), and a pointer in `CLAUDE.md`.
6. **Run** `make docs.check`, `make examples.check`, and each script's tests.

## Status and limits

- **Evals.** Fourteen cases are written (four each for `confit-docs` and `confit-examples`, three each for `confit-feature` and `confit-website`), each checked against the format `claude plugin eval` reads, and each describes behaviour that stays true as the repository changes (none names a gap that has since been closed). None has been run: the one inline run, of the docs full audit, was of an older version of that case. Nothing has been run through a runner or viewer, and the skill descriptions have not been tuned for triggering.
- **A name proves presence, not that the test bites.** The tool shows the capability is exercised in executable text; the red proof and the skill's judgment show the test fails when it breaks.
- **A promise with no name is invisible to the tools.** A syntax or a behaviour is checked only by the skills reading the DSL notes, the CHANGELOG and the suites.
- **`check-docs.py` cannot judge an explanation.** It finds the missing mention, not the unclear sentence.
- **Paths are this repository's.** The suite names are written for the current layout.
- **Three pages are over 500 lines** (`matchers-and-patterns.md`, `suite-setup.md`, `test-file-format.md`); the docs checker warns, and splitting them was deliberately skipped.

## Ideas, not built

Candidates from the same session, each with its own boundary if it is ever built:

- **`confit-test-health`** (deferred on purpose): a unit-test steward for redundant, flaky and weak tests. A first version with hand-made tools was built and removed: mutation testing is better done with Stryker.NET than with a custom operator-flip tool, so this waits for that integration. Evidence it is worth doing: the unit-test audit (13 redundant tests found) and one live finding, a path-agnostic `ignore` in `ResultMatcher` that survived the whole suite and is now covered by three tests.
- **`confit-release`**: the gate, the pack check and upgrade notes before a release. It would propose and never tag or push.
