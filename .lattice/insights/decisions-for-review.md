# Decisions for review

Calls made during the must-have run while the user was away, with the reasoning, the options considered and what was picked, so they can be reviewed or overturned later. Newest last. Each entry says how to undo it. Anything that was skipped is in `deferred-must-haves.md` (created only if something is deferred).

Standing rules the run follows: nothing is pushed; no release or version is decided here (the CHANGELOG records changes under Unreleased); a test is never weakened to pass; `operational-learnings.md` is not written without approval.

## How to read an entry

**Decision** — what was chosen. **Options** — what else was on the table. **Why** — the deciding reason. **Review if** — what would make you want to overturn it. **Undo** — where and how.

---

## Run order

**Decision:** FIX-003, then TOOL-008, ASSERT-006, ASSERT-010, ASSERT-007, ASSERT-008, ASSERT-009, FLOW-003, FLOW-006, MOCK-001, MOCK-002, then a closing commit.
**Options:** the roadmap's wave order (TOOL-008 in wave 1, before ASSERT-*); the user's list, which omitted TOOL-008.
**Why:** the user asked for TOOL-008 right after FIX-003 (reply at the FIX-003 design checkpoint). Everything else is the user's order.
**Review if:** you want a different order — it only matters for the dependencies in each spec's `depends_on`.
**Undo:** n/a.

## FIX-003 (approved by the user at the design checkpoint)

These four were put to the user and approved; they are recorded so the later features can be read against them.

1. An absent semantic field becomes a failure in `MatchResponseBody`, editing one test (`ResultMatcherTests…ThrowsNamingTheAbsentField`). `SemanticMatcher.Apply` keeps its old contract.
2. `make pack.check` and the `pack` gate stage are added by FIX-003, not TOOL-008.
3. The release version is the user's, later. The breaking changes (transitive FluentAssertions reference gone; the exception type changed) are listed in the CHANGELOG under Unreleased.
4. No internal `VerificationFailure` type; failures are strings until a feature needs a kind.

## Known flaky unit test (gate policy)

**Decision:** when `HttpReadinessProbeTests.TryProbe_ServerReturns500_ReturnsFalse` fails once, the run reruns the unit stage and proceeds if it passes; the flake is reported, not fixed in this run.
**Options:** fix `TestPort.GetFree()` (it hands out a port that another test host can take before it is bound) now; rerun-and-report; skip the test.
**Why:** it is pre-existing and unrelated to every feature here, the fix touches test infrastructure shared by many tests, and skipping a test is a weakening. It failed twice in the whole run (net9.0 earlier, net10.0 during FIX-003), and passed on rerun both times.
**Review if:** the gate fails on it more often. A fix is a small change in `test/ConfIT.UnitTest` (hold the listener until the server starts, or retry on `Address already in use`).
**Undo:** n/a.

## FIX-003 implementation notes worth a look

- `SemanticMatcher.Apply` (public) keeps its contract by delegating to the new internal `Evaluate`; one edge differs (an unknown matcher name in a later spec now throws even after an earlier spec failed). The pipeline validates names first, so only a direct caller could notice. Logged in the context doc.
- The pack check prints the existing NuGet audit warnings (NU1902) from WireMock's transitive packages. They are real and pre-existing, so they are not hidden.
