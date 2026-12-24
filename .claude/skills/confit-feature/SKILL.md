---
name: confit-feature
description: Carry a ConfIT change from idea to done without leaving a place untouched. Covers a new DSL key, matcher, operator, generator, fault or suite.config.yaml setting, a behaviour change to an existing capability, a new extension point or public API, and packaging changes. Writes the footprint first (every place the change must reach - source, unit tests, both example suites, the vocabulary checks, the shipped skills, the docs and their entry points, the website, CHANGELOG and CLAUDE.md), coordinates Lattice, confit-examples and confit-docs, and checks the diff against the footprint before calling the feature done. Use whenever the user wants to add, extend, change or remove a ConfIT capability, asks "what else do I need to touch", "is this feature done", "what's the definition of done" or "wrap this up", or has just finished coding and wants it closed out. Trigger on short requests too, such as "add a matcher for X", "new DSL key", "we changed how retry works". Maintainer-only skill for the ConfIT repository.
---

# confit-feature

A ConfIT feature is never one file. The 14 must-have features each touched between 17 and 37 files. The core ones were touched every time: the pipeline, the model, unit tests, an example, the CHANGELOG, `CLAUDE.md`. The edges were not. The NuGet readme was touched by 0 of the 14, the website by 0, the root README by 1, and the pages where a feature meets filtering, `depends:` and AppLauncher by 0. The docs audit and the examples audit later found exactly those places stale or missing (19 documentation gaps in the first docs audit, plus a config key and several matchers with no example). Nobody forgot out of carelessness: the footprint lived in people's heads.

This skill puts the footprint on paper before the first line of code and checks the diff against it at the end. It does not write the feature and does not replace Lattice, `confit-examples` or `confit-docs`; it makes sure each one gets its turn, in the right order, with a proof.

## Phases, with two gates

**1. Classify and plan (then stop for approval).**
- Classify the change (`references/touchpoints.md`): **A** a new key, value, matcher, operator, generator, fault or config setting; **B** a behaviour change to an existing capability; **C** a new extension point or public API; **D** packaging, build or tooling.
- Write `tmp/feature/<id>/footprint.md`: one line per touchpoint in the table for that class, each marked **DO** (with the file or page you expect) or **N/A** (with a reason from the allowed list). Add the existing capabilities this one interacts with (filtering, `depends:`, retry, teardown and hooks, AppLauncher, failure output, extension points): each is a page that may need a sentence even when its reference page has none.
- Say whether it needs an upgrade entry (anything that breaks, changes behaviour or needs action) and note that the version number is the maintainer's call. Summarise in plain language and **stop**.

**2. Spec and design.** The repository records every feature as a spec and a context doc under `.lattice/` (14 of 14 did). With Lattice installed, use `requirement-forge` then `design-blueprint`; otherwise write the same two documents by hand. Hold these constraints: public APIs gain overloads, never optional parameters; `BaseTest`'s constructors and protected virtuals, `MatchResponseBody`/`MatchResult` and the 3-column test rows stay; code builds on net9.0 and net10.0; a vocabulary is a `["name"] =` dictionary in `src/` so the tools read it instead of a copy.

**3. Build, inside-out.** Follow the pipeline: model, then reader and hydration, then variable injection, then `BaseTest` and the runner, then matching and verification. Unit tests go with the code, and a negative path is proven in the pipeline harness (`test/ConfIT.UnitTest/Pipeline/`), never in an example suite. With Lattice installed use `code-forge`.

**4. Hand over, in this order** (docs link examples, and examples need the code):
- a capability with no name in `src/` (a syntax, a behaviour) is invisible to `make examples.check` and `make docs.check`: name it in the footprint so the example and the doc page are planned by hand, and add it to `.claude/skills/confit-examples/references/known-gaps.md` with the reason if its example comes later.
- examples: `confit-examples`. Behaviour changes that make an existing example's expectation wrong are edited here, in the feature's own commit, and listed in the report; `confit-examples` only adds.
- the checks that read the code: `make skills` (a valid new key must pass `tools/check-testcases.py`; 11 of 14 features had to teach it something), then the shipped skills' references where they state a limitation the feature removes.
- documentation: `confit-docs` as a scoped audit of the capability. It covers the reference page, the entry points (README, NuGet readme, the page's sidebar id), the cross-cutting pages and the upgrade entry.
- the website: `confit-website` as a scoped audit once the docs are done, so the homepage cards and hero are judged against the new capability list (they are the pitch), the sidebar categories and descriptions still fit, and the built site and the deploy are checked (`make website.check`).
- `CHANGELOG.md`, in its unreleased section, with the right note (Breaking, Behaviour change or Compatibility), and `CLAUDE.md` where the DSL notes change. When the order of `RunTest` changes, the three pipeline-order docs move together: `doc/test-execution-flow.md`, `CLAUDE.md` "Core Components" and `.lattice/insights/architecture.md` "Current Architecture".

**5. Close (the second gate).** Run the footprint check against the diff (`references/definition-of-done.md`): every DO must show as touched and every N/A must still hold. Then `make docs.check`, `make examples.check` (no gap left for this capability), the gate (`bash .lattice/scripts/run-verification.sh .lattice/verification.yaml`), and a review. Report what was done, any N/A you changed your mind about, and anything unproven. One commit per feature, only when asked.

## Rules, and why

- **Plan the footprint before coding.** A list written afterwards records what happened; one written before is the thing you check against.
- **N/A needs a reason from the list.** "Not needed" is how the NuGet readme stayed untouched 14 times. The allowed reasons are in `references/touchpoints.md`.
- **Look at the edges on purpose.** After the core files, ask which other capability's behaviour this changes, and open that page.
- **An example must bite, and a new config key or value gets one.** The `redactHeaders` setting shipped with no example, and several matchers shipped with none; the last four were only demonstrated once a service route existed for them. `make examples.check` lists the gaps; do not leave one open.
- **Never weaken a test or an example to finish.** A failing check is information; report it.
- **Never tag, push, publish or choose a version**, and never write learnings into the Lattice learnings file: report candidates to the user.
- **Local first.** Do not wire anything into CI or the gate unless asked.
- **Say what you could not verify**, such as a suite you did not run.

## Reference files

| Read | When |
|---|---|
| `references/touchpoints.md` | Classifying the change and writing the footprint: the touchpoint table per class, the measured evidence, the allowed N/A reasons |
| `references/definition-of-done.md` | Closing a feature: the ordered checklist, the footprint check, the commit message and the report |
