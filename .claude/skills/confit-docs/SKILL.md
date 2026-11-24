---
name: confit-docs
description: Audit and update the ConfIT documentation so it matches the code and the example suites. Use whenever the user asks to document a feature or "what we just built", to check whether the docs are up to date, to find what is missing or undocumented in doc/, the README, the NuGet readme, the website sidebar or homepage, to write an upgrade note, a how-to guide or a troubleshooting page, or after any change to src/ConfIT, example/ or CHANGELOG.md. Trigger even when the request is short, such as "update the docs", "is anything undocumented", "docs gap", "write docs for this", "prepare the docs for release" or "make sure the docs match the code". Maintainer-only skill for the ConfIT repository.
---

# confit-docs

Documentation rots in a specific way: the code gains a capability, a reference page gains a paragraph, and nothing else changes. The README still lists the old matchers, the failure page lacks the new messages, the filtering page doesn't say what happens to cleanup steps. This skill is the one place that defines what "documented" means, how a gap is found, and how it is closed, so that two sessions weeks apart do the same job the same way.

## The write boundary (a hard rail)

This skill changes **documentation**, and **only** when a capability has no example or an example is wrong, the **component and integration example files**. It never changes library code.

| May change | Never |
|---|---|
| `doc/**`, `README.md` | `src/` (the library), `test/` (the unit tests) |
| `website/sidebars.js`, the homepage cards in `website/src/components/HomepageFeatures/` | `tools/`, the `Makefile`, CI, `.lattice/`, `CLAUDE.md`, `CHANGELOG.md`, `skills/` |
| `example/User.ComponentTests`, `User.IntegrationTests`, `User.ComponentTests.AppLauncher`: `TestCase/**`, `Hooks/*.yaml`, `suite.config.yaml` | the sample service (`example/User.Api`, `example/JustAnotherService`) and any C# file, including test classes and fixtures |
| the example projects' `.csproj`: **added** `<None Update>` lines only, to register a new example file | any other change to a build file |

A change outside the left column is not a smaller version of the job; it is a different job, for a maintainer. When a doc or an example can't be done inside the boundary (an example needs a field the sample service doesn't return, the code has a bug, a message is unclear), **stop, write it in the report** with the exact change you'd propose, and carry on with what you can do. Don't make the change, don't work around it by bending an example, and don't weaken an example to make it pass.

The boundary is enforced, not trusted: before the update phase run `python3 .claude/skills/confit-docs/scripts/check_boundary.py snapshot`, and before reporting run `... check`. It fails on any change outside the table, on a build-file line removed or edited, and on a commit. Put its verdict in the report. Never leave a violation in place to fix later: revert it (`git checkout -- <file>` for a tracked file you changed, or delete the file you created) and re-check.

## Two phases and a gate

It has two phases with a gate between them. **Audit** finds gaps and ends in a written report, then stops. **Update** acts only on gaps the user has approved.

## Where the truth comes from

Use these in order, and never document from memory.

1. **The example suites (`example/`) are the feature map.** Each file opens with a comment naming one capability, CI proves it works, and the docs link to it as a "Live example". Start from what the library demonstrably does.
2. **The source (`src/ConfIT/`) is the completeness check.** Examples can't show a capability nobody wrote an example for. Every DSL key, config key, matcher, operator, generator, fault, MSBuild property, environment variable, extension point and public exception must be documented.
3. **`CHANGELOG.md` `[Unreleased]`** says what changed for people who already use ConfIT. Each behaviour or compatibility note needs an upgrade entry.
4. **The docs themselves**, checked against the code: quoted failure messages, counts and behaviour claims must still be true.

The deterministic part of that work is a script that already exists. Run it first and build on it instead of redoing it by hand:

```bash
python3 tools/check-docs.py                    # errors fail (exit 1); warnings are likely gaps
python3 tools/check-docs.py --format json      # the same, machine-readable
python3 tools/check-docs.py --map              # the feature map: capability, example files, pages that link it
python3 tools/test_check_docs.py               # its own tests (run after editing the tool)
```

What it cannot see is yours to judge: whether an explanation is good enough, whether a feature's interactions are explained where a reader would look, whether a task needs a guide, and which page owns a new concept.

## Choosing the mode

| The user says | Mode | Scope |
|---|---|---|
| "audit the docs", "what's missing", "are the docs up to date" | **Full audit** | every capability |
| "document what we just built", "docs for the retry feature", after finishing work | **Scoped audit** | the capabilities touched since a base (git) or named by the user |
| "go ahead", "fix those gaps", a report exists and is approved | **Update** | the approved gaps only |

A request that mixes them ("audit and fix everything") still runs audit, then stops at the gate: the user decides which page-level changes to accept.

## Phase 1: Audit

1. **Run the script** with `--format json` and `--map` and keep the output in `tmp/docs-audit/` (git-ignored; create it). Don't re-derive what it already proved.
2. **Set the scope.** For a scoped audit, find the touched capabilities from git: `git log --oneline <base>..HEAD` and `git diff --stat <base>..HEAD -- src/ConfIT example CHANGELOG.md`, where the base is the one the user gives, else the last tag, else `main`. Map each changed file to a capability through its example file name and the surface names (see `references/page-ownership.md`).
3. **Walk each capability in scope.** Read its example's header comment, then the owning doc section (ownership map), then ask the questions in `references/feature-checklist.md`. Open the pages; a grep hit is not the same as an explanation.
4. **Check the docs against the code.** For every fenced block that quotes a failure or error message, grep a distinctive fragment in `src/` and `test/`; a message that no longer exists is drift. Check numeric claims ("three skills", counts of matchers) against the repository.
5. **Record gaps** using the kinds, severities and report format in `references/gap-taxonomy.md`. Merge the script's findings with your own, one entry per gap, each with evidence (file and line, or the missing term) and a proposed fix. Rank by what a reader loses: entry points and wrong statements first, missing guides next, polish last.
6. **Write the report** to `tmp/docs-audit/gap-report.md`, summarise it in plain language in the conversation (counts by severity, the top gaps, what needs approval), and **stop**. Ask which gaps to apply. Do not edit anything under `doc/` in this phase.

## Phase 2: Update

Take the boundary snapshot first (`scripts/check_boundary.py snapshot`). Act only on approved gaps, in this order: wrong statements and broken references, then missing sections on existing pages, then new pages, then entry points.

**Mechanical fixes need no approval**: a broken link or anchor, a wrong count, a missing row for an existing page in the README or sidebar, a missing keyword in an existing README row, a "Live example" link added to a section that already has the example, a quoted message corrected to match the code. **Everything else needs approval**: creating, moving, splitting or deleting a page, rewriting what a section claims, changing the homepage cards, replacing `doc/doc-strategy.md`. Building a missing example (a new example file, a test added to an example file, an additive example-service endpoint) is approved the same way as any other gap: approving the report approves the examples it proposes.

For each gap:

1. **Find the owner page** (`references/page-ownership.md`) and read the whole page first, so you extend it instead of duplicating it. One concept lives on one page; other pages link to it.
2. **Write from the templates** in `references/page-templates.md`, in the voice and snippet style of `references/writing-standards.md`.
3. **Take examples only from `example/`, and build the ones that are missing.** Open the file and confirm it really shows what you are about to claim, then link it as `📄 Live example:`. If the capability has no example in the component or integration suites, build one first (`references/example-building.md`): the examples are both the docs' ground truth and CI's regression gate, so a capability without one is a gap in both. Prove it with the make targets, then link it. Never write a doc snippet that pretends to be a live example.
4. **Refresh the entry points** whenever a page gained or lost a capability (`references/entry-points.md`): README rows and bullets, the NuGet readme, `website/sidebars.js`, the homepage cards.
5. **Re-run the script** after each batch and fix anything you introduced. A new page that the sidebar or README doesn't list is an error, by design.
6. **Offer the site build** (`cd website && npm ci && npm run build`; it needs the network once and fails on a broken link). Offer it; don't force it.
7. **Check the boundary** (`scripts/check_boundary.py check`) and show the result.
8. **Report**: gaps closed, gaps remaining and why, the examples built (files, tests, make targets and counts), and any checker rule you believe is wrong. Leave the changes uncommitted unless asked.

## Rules, and why

- **Never document from memory.** Read the code or the test and quote messages verbatim. A paraphrased message can't be searched for, and it drifts silently.
- **Examples come from `example/` only.** CI runs them, so they can't rot unnoticed; an example written into a doc has no such guard.
- **Stay inside the write boundary** (above). If the docs need something the code lacks (a clearer message, a missing behaviour, an endpoint an example would need), report it with the change you'd propose; a maintainer makes it. Within the boundary, examples are only **added** (new files, new tests), never a changed expectation, and every one must pass its suite's make target before it is reported.
- **When the checker is wrong, say so.** `tools/check-docs.py` is outside the boundary: name the false positive and the fix you'd propose in the report, and leave the tool alone. Silencing a rule quietly teaches the next session to ignore it.
- **Flag a behaviour change that has no CHANGELOG note.** The CHANGELOG feeds the upgrade page; this skill doesn't write it, but it notices the hole.
- **Local first.** Don't wire anything into CI, `make ci` or the verification gate unless the user asks.
- **State what you couldn't verify.** If you didn't build the site, or only read a page, say so.

## Reference files

| Read | When |
|---|---|
| `references/gap-taxonomy.md` | Classifying a gap, ranking it, writing the report |
| `references/feature-checklist.md` | Walking a capability through the questions every feature must answer |
| `scripts/check_boundary.py` | Before the update phase (`snapshot`) and before reporting (`check`) |
| `references/example-building.md` | A capability has no example: where to build it, the repository's example rules, how to prove it |
| `references/page-ownership.md` | Choosing the page for a concept; deciding whether a new page is justified |
| `references/page-templates.md` | Writing a reference section, a guide, an upgrade entry or a troubleshooting entry |
| `references/writing-standards.md` | Voice, snippet language, live-example and link rules, length limits |
| `references/entry-points.md` | Refreshing README, NuGet readme, sidebar, homepage cards and the strategy pointer |
