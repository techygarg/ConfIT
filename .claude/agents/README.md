# Maintainer agents

Subagents for working on this repository with Claude Code. Like the maintainer skills in `.claude/skills/`, they are not
part of the NuGet package or the agent plugin; they exist to make repeated maintenance work cheaper and more reliable.

They came out of the 4.0.0 pre-release review, which ran five rounds of review, fix and verify. Three costs kept
repeating: reading code and running tests in the main session for every fix, writing every review brief from scratch,
and hand-writing release notes that the final gate still found gaps in. Each agent takes one of those jobs, works in its
own context, and hands back a short report in a fixed shape.

## The agents

| Agent | Job | Changes files? | Why it exists |
|---|---|---|---|
| [`finding-fixer`](./finding-fixer.md) | One finding in: failing test, smallest fix, `make unit`, a 40-line report | library and unit tests only | Keeps the read / red / fix / green loop (about 60 times in that review) out of the main context; several can run at once in separate worktrees |
| [`change-auditor`](./change-auditor.md) | Read-only review of a change set from one angle (correctness, contract, tools), at most 8 findings | no | The audit of each round's own fixes found about 15 regressions; this makes that step consistent and cheap |
| [`release-notes-keeper`](./release-notes-keeper.md) | Keeps `CHANGELOG.md` and `doc/upgrading.md` true to the code; proposes the version | those two files | Nothing else owns them (`confit-docs` leaves them alone), and they are what an upgrading user reads |

The verification itself is already covered: `make ci` locally, or the `lattice:verifier` agent for the configured
gate (`.lattice/verification.yaml`).

## How they fit together

The main session is the orchestrator. It owns the ledger and every decision; the agents only read and report, or make
one bounded change.

1. `change-auditor` reviews the change set and reports findings.
2. The orchestrator triages each one: fix it, defer it to the user, or drop it (with the reason), and records that in
   the ledger.
3. `finding-fixer` takes the findings to fix, one per call. Unit-level fixes can run in parallel with
   `isolation: worktree`; the example suites use fixed ports, so the orchestrator runs them once afterwards.
4. `release-notes-keeper` brings the CHANGELOG and the upgrade guide in line with what changed.
5. The orchestrator runs the full gate (`make ci`). The next round's `change-auditor` reviews these fixes too, because
   fixes are where regressions come from.

## The ledger

`tmp/review-ledger.md` (git-ignored) is the shared memory of a review: what was fixed, decided, deferred for the user,
and dropped with the reason. Every agent reads it first, and the auditor reports only what is not already in it, so
rounds do not repeat each other and a later session continues instead of rediscovering. The orchestrator writes it;
agents only read it.

## Rules every agent follows

- One job and one scope per call; a short report in the agent's fixed shape.
- Decisions that change what a released suite does, version numbers and public contracts go back to the orchestrator
  and the user.
- No `dotnet` or `make` from read-only agents; no example-suite runs from fixers (fixed ports).
- Nothing is committed or pushed by an agent.

## Adding an agent

Add one when a job repeats, needs its own context, and can report in a fixed shape. A job that is a fixed input with
an expected outcome is a test, not an agent: add it to the test suite or a `make` target instead. Write the file in this
folder with `name`, `description` (when to use it, in one paragraph), `tools` and `model`, and add its row above.
