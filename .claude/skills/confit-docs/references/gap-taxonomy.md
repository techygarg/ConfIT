# Gap taxonomy and the report

A gap is a specific, checkable way in which a reader loses something. Classify each one so that the report can be ranked, so that two audits describe the same hole the same way, and so that the update phase knows what to do about it.

## Kinds

| Kind | What it is | Found by | Needs approval to fix? |
|---|---|---|---|
| **G1 Surface** | A DSL key, config key, matcher, operator, generator, fault, MSBuild property, environment variable, overridable member or public exception that no page mentions, or mentions only in prose, or not on the page that owns it | script `surface` | Adding a section: yes. Adding a mention to an existing section: no |
| **G2 Orphan capability** | An example suite file shows a capability that no page links | script `examples` | No: add the link where the page already explains it. Yes if no page explains it |
| **G3 Undemonstrated** | A capability no example suite shows | `make examples.check` (a gap), or a row of `.claude/skills/confit-examples/references/known-gaps.md` | The fix is an example request for `confit-examples` (`tmp/handoff/example-requests.md`), which builds it inside its own boundary; this skill never builds one. Approving the report approves sending the request |
| **G4 Entry point** | README, NuGet readme, sidebar, homepage cards or a skill count that disagrees with the pages or the code; a README row that no longer lists a page's capabilities | script `entry-points` plus judgment | Counts, rows, sidebar entries: no. Homepage cards: not yours to change (hand to `confit-website`) |
| **G5 Cross-cutting** | A capability is explained on its owner page, but a page where it interacts with another feature says nothing (filtering, `depends`, retry, hooks, AppLauncher, failure output, extension points) | judgment and `feature-checklist.md` | Adding a short section or note: no. Restructuring: yes |
| **G6 Missing page** | A task that spans several pages has no guide, or a recurring question has no page (upgrading, troubleshooting, rerunnable suites, asynchronous work, simulating a failing dependency) | judgment | Yes |
| **G7 Upgrade** | A `**Compatibility:**`, `**Behaviour change:**` or `**Breaking**` note in the unreleased section of `CHANGELOG.md` with no entry in `doc/upgrading.md` | script `changelog` | Creating `doc/upgrading.md`: yes. Adding an entry: no |
| **G8 Drift** | The docs say something the code no longer does: a quoted message that does not exist, a described default that changed, a wrong count | judgment (grep) | No for a corrected quote or number; yes for a rewritten explanation |
| **G9 Broken reference** | A relative link or anchor that does not resolve | script `links` | No |
| **G10 Structure** | A page over the length limit, two concepts on one page, a page in the wrong sidebar category | script `structure` plus judgment | Yes |
| **G11 Quality** | An explanation that a newcomer could not follow: no why, no edge case, an example that does not match the text | judgment | Only report with evidence (the sentence and why it fails); fixing is a rewrite, so yes |

## Severity

- **High**: a reader can't find or learn a shipped capability, or is told something false. G1 errors, G8, G9, G7, G4 counts and missing headline features.
- **Medium**: findable but incomplete or hard to reach. G2, G5, G6, G4 rows.
- **Low**: polish and hygiene. G3, G10, G11 and prose-only mentions.

When two gaps share a fix (a new page closes four G1 items), report them as one entry with the items listed, so the user approves one decision, not four.

## Report format

Write `tmp/docs-audit/gap-report.md`. Keep it scannable: the summary first, then entries in rank order.

```markdown
# Documentation gap report

Date, branch and commit audited, scope (full, or the base and the capabilities), the script's counts
(errors, warnings), and what was and was not verified (site build, quoted messages, etc.).

## Summary
| Severity | Gaps | Need approval |
|---|---|---|
| High | n | n |
...
Top three things a reader loses today, in one sentence each.

## Gaps
### D-001 [High] G4 Entry point: the NuGet readme lists three matchers and "Two agent skills"
- **Where**: doc/Package.Readme.md:87, :14-18
- **Evidence**: skills/ holds three SKILL.md files; the readme names only ignore, pattern, semantic
- **Fix**: rewrite the "What It Does" bullets from the current feature map; correct the count
- **Approval**: no (counts) / yes (new bullets are a rewrite)
- **Source**: script (count), judgment (bullets)

## Examples to build (capabilities with no example)
- `isUrl`, `oneOf`: matchers covered by unit tests only. Propose: `NN-semantic-matchers.yaml` in the component and integration suites, using an additive `/api/examples/5` endpoint; tests `GetExample_TypeAndChoiceMatchers`...

## Checker findings I think are wrong
- (none) / rule, why, proposed change

## Not checked
- site build, anything else
```

An **example request** names the capability (the surface items as `python3 .claude/skills/tools/example-coverage.py` prints them), the page and section that will link the example, which suite lacks it, and the gap it closes. Where an example can't be built from the existing endpoints, `confit-examples` reports it as blocked or proposes a route; this skill only records that its docs section is waiting.

## Writing a good entry

- **Evidence is a location or a term, not an opinion.** "doc/failure-output.md has no mention of `Failed after`" can be checked; "failure docs feel thin" cannot.
- **The fix names the page and the section.** "Add a 'Retry and mock failures' section to failure-output.md" rather than "document failures".
- **Say who is affected.** One clause: a QA engineer upgrading, a developer overriding `Verify`, a visitor reading the NuGet page.
