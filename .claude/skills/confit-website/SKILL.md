---
name: confit-website
description: Keep the ConfIT website (website/, the Docusaurus site that publishes doc/) true, complete and good. Checks that the site builds clean, every published page is routed, searchable and linked to files that exist, that the hero, homepage cards, sidebar categories, footer and story page still say what the library and the docs say, that the live site matches the build, and finds opportunities to make it better. Use whenever the user says "sync web", "sync the website", "check the website", "is the site up to date", "audit the site", "does the site show the right data", "website gap", "update the homepage", "is the docs site deployed", or after finishing a feature, a docs change, a release or a dependency bump that touched website/. Trigger on short requests too. Maintainer-only skill for the ConfIT repository.
---

# confit-website

The site is not a copy of the docs; it is what a reader sees after the docs, the sidebar, the config, a rewrite plugin and a build have all had their say. Any of them can drift while `doc/` stays correct: a page the sidebar forgot, a link rewritten to a file that no longer exists, a homepage card that undersells the library, a hero sentence that still describes last year's feature set, a deploy that failed so the live site is a version behind. `confit-docs` keeps the **text** true; this skill keeps the **site** true, and looks for ways to make it better.

## The write boundary (a hard rail)

This skill owns `website/` and nothing else.

| May change | Never |
|---|---|
| `website/docusaurus.config.js`, `website/sidebars.js` (categories, labels, descriptions, order) | `doc/**`, `README.md`, `CHANGELOG.md` (that is `confit-docs`: hand it the request) |
| `website/src/**` (homepage, story page, components, CSS, the remark plugin) | `src/`, `test/`, `example/`, `skills/`, `tools/`, `Makefile`, CI workflows, `CLAUDE.md`, the rest of `.claude/` |
| `website/static/**` (images, favicon) | `website/package.json` and `package-lock.json` (Dependabot owns them; see the dependency policy in `.github/dependabot.yml`) |
| `tmp/website-audit/**`, `tmp/handoff/docs-requests.md` (git-ignored scratch) | |
| the checker and its tests: `.claude/skills/tools/check-website.py`, `test_check_website.py` | |

Two things sit on the line and are settled here once. **A new page's id in `website/sidebars.js`** is added by whoever creates the page (`confit-docs` does it as a mechanical fix); this skill owns everything else in that file. **Wording on the site that repeats the docs** (the hero, the cards) belongs here, but its truth comes from `doc/` and the code: when the site is right and the doc is wrong, write a request for `confit-docs` in `tmp/handoff/docs-requests.md` instead of fixing the doc.

When the work needs something outside the left column, **stop and put it in the report** with the exact change you'd propose. Before reporting run `git status` and `git diff --stat` and put them in the report: every changed file must be in the left column, and nothing is committed. Revert a violation, don't leave it for later.

## Two phases and a gate

**Audit** finds problems and ends in a written report, then stops. **Update** acts only on what the user approved. The one exception is a *mechanical fix* (a wrong count, a dead link target, an id the checker proved is wrong, a missing `alt`), which needs no approval.

## Where the truth comes from

Never judge the site from memory of the site. In order:

1. **The checker** (`make website.check`) proves the mechanical part: the build, routes, search, links into the repository, images, numeric claims, page heads, and (with `--live`) the deployed site. Run it first and build on it.
2. **The code and the docs** are the truth for what the site *says*: `doc/*.md` (what each page covers), `make docs.check` and `python3 .claude/skills/tools/check-docs.py --map` (the capabilities), `src/ConfIT/ConfIT.csproj` (package id, description, target frameworks), `CHANGELOG.md` (the latest release and the unreleased section), `skills/*/SKILL.md` (the agent skills).
3. **The built site** (`website/build/`, or a local `npm run serve`) is the truth for what a reader *sees*; the source is not. Read the built HTML of any page you change.
4. **The live site** (`https://techygarg.github.io/ConfIT/`) is the truth for what is deployed.

```bash
make website.check                                               # builds the site, then every check; errors fail, warnings are opportunities
make website.check ARGS=--live                                   # the same, plus the deployed site (make would take a bare --live as its own option)
python3 .claude/skills/tools/check-website.py --no-build        # reuse website/build (fast, after a build)
python3 .claude/skills/tools/check-website.py --live            # also compare with the deployed site and the last Deploy Docs run
python3 .claude/skills/tools/check-website.py --inventory       # every published page: sidebar category, lines, title, searchable
python3 .claude/skills/tools/check-website.py --format json     # machine-readable
```

## Choosing the mode

| The user says | Mode | Scope |
|---|---|---|
| "sync web", "audit the site", "is the website up to date", "check the website" | **Full audit** | every surface in `references/site-anatomy.md` |
| "we just changed X, does the site still show the right thing", after a feature or release | **Scoped audit** | the surfaces that read what changed (the map in `site-anatomy.md`: each surface names its source) |
| "is it deployed", "is the live site current" | **Live check** | `--live` and the deploy run, nothing else |
| "go ahead", "apply W-001 to W-005", a report exists and is approved | **Update** | the approved findings only |

A request that mixes them ("sync it and fix everything") still runs the audit and stops at the gate.

## Phase 1: Audit

1. **Run the checker** (`make website.check ARGS=--live` for a full audit; plain `make website.check` skips the network) and keep the output in `tmp/website-audit/checker.txt`. If the build fails, that is the first finding; stop auditing the rest from stale output.
2. **Set the scope.** For a scoped audit, find what changed from git (`git log --oneline <base>..HEAD`, `git diff --stat <base>..HEAD -- doc src/ConfIT CHANGELOG.md skills`; the base is the user's, else the last tag, else `main`) and map it to the surfaces that read it, using the table in `references/site-anatomy.md`.
3. **Walk each surface in scope** with the questions in `references/audit-checklist.md`: read the source of the surface, then the source of its truth, then the *built* page. A grep hit is not a read.
4. **Look for opportunities** with the lenses in `references/audit-checklist.md` (findability, first impression, navigation, reading experience, accessibility, trust, maintenance). An opportunity is a proposal with the evidence for it and a cost, never an edit.
5. **Write the report** to `tmp/website-audit/report.md` in the format of `references/report-format.md`. Summarise it in plain language in the conversation (counts by severity, the top findings, what needs approval) and **stop**. Ask which findings to apply. Don't change anything under `website/` in this phase, except to build it.

## Phase 2: Update

Act only on approved findings, in this order: broken things (a failing build, a dead link, a missing route), then wrong statements (a stale count, a card or hero that contradicts the docs), then missing things, then opportunities.

**Mechanical fixes need no approval**: a link target the checker proved dead, a count the checker proved wrong, an id in the sidebar that names no page, a missing `alt`. **Everything else needs approval**: changing the hero, the homepage cards or the story page (the public face), reordering or renaming sidebar categories, anything that changes the look (CSS, fonts, colours), adding or removing a plugin or a dependency, deleting an asset.

For each finding:

1. **Read the surface in `references/site-anatomy.md` and its source of truth** before you edit, so the change says what the docs say.
2. **Keep the site's own patterns**: the markup, the CSS variables (`--confit-*`), the existing components. Change copy before structure and structure before style.
3. **Rebuild and read the built page** (`cd website && npm run build`, then the page under `website/build/`); for a visual change, `npm run serve` and look at it, in both colour modes and at a narrow width. Say in the report what you looked at; if you could not look at it, say so and don't claim it works.
4. **Re-run the checker** after each batch and fix what you introduced.
5. **Show `git status`** and confirm every changed file is in the left column.
6. **Report**: findings closed, findings remaining and why, requests handed to `confit-docs`, and any checker rule you believe is wrong. Leave the changes uncommitted unless asked.

## When the site is right and the doc is wrong (and the reverse)

The site renders `doc/` in place. If a page reads badly *because the doc is wrong or thin*, that is a docs finding: record it in `tmp/website-audit/report.md` and hand it over in `tmp/handoff/docs-requests.md` (the finding, the page, the proposed fix). If a doc is right but the site shows it wrongly (a link rewritten to the wrong place, a table that renders broken, a diagram that does not draw), that is this skill's.

## Keeping the checker honest

The checker is the part that can be wrong. When it reports something you have proven is not a problem, or misses something you found by reading, fix the checker (and its test in `.claude/skills/tools/test_check_website.py`) in the same change, not the report. A new class of mechanical problem you found by hand becomes a check.
