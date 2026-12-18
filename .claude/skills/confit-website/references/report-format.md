# Report format

Write `tmp/website-audit/report.md` (git-ignored; create the folder). Summarise it in the conversation in plain language and stop at the gate.

```markdown
# Website audit

Date: <YYYY-MM-DD>   Base: <commit or tag the scope was measured from>   Scope: <full | the surfaces touched>

## What was proven
- Checker: `make website.check ARGS=--live` → <N error(s), M warning(s)>; build <ok | failed>; live <matches | differs: ...>
- Pages read on the built site: <list>   Not looked at: <list, with why>

## Findings
### W-001 [High|Medium|Low] <kind>: <one-line title>
- Where: <file:line, or the built page>
- Evidence: <what the checker printed, or what you read in the source and in the truth>
- Fix: <the exact change, old and new text side by side for copy>
- Needs approval: <yes | no (mechanical)>

## Opportunities
### O-001 [S|M|L] <lens>: <title>
- Evidence / Proposal / Cost

## Handed to confit-docs
- <page>: <the doc change the site needs> (also written to tmp/handoff/docs-requests.md)

## Write boundary
<git status --short and git diff --stat, pasted; every changed file inside website/ or tmp/>
```

## Kinds and severities

| Kind | Meaning | Default severity |
|---|---|---|
| `build` | the site does not build, or prints a warning | High |
| `route` | a published page has no route, or is not searchable | High |
| `link` | a link to a file or page that does not exist | High |
| `deploy` | the deploy failed, or the live site differs from the build | High |
| `stale` | the site states something the docs or the code no longer say (hero, cards, descriptions, counts) | Medium |
| `missing` | the site omits something a reader needs (a capability in the pitch, a footer link) | Medium |
| `head` | a page head defect: title, description, h1, alt | Low |
| `opportunity` | a way to make the site better, not a defect | S, M or L |

Rank by what a reader loses: a page that is not there before a page that is wrong, wrong before missing, defects before opportunities.
