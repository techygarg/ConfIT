# Entry points

A reader meets ConfIT through a handful of front doors long before a reference page: the NuGet page, the README, the website homepage and sidebar. They are written once and then drift, which is why they are where most gaps start. Refresh them whenever a page gains or loses a capability. The script checks the structure (every page listed, counts correct); the wording is yours to judge.

## README.md

- **The feature bullets** near the top ("Rich assertion model", "Declarative data flow", ...) describe what ConfIT can do. Each bullet names the capabilities a reader would search for. Re-read them against the feature map; a bullet that lists three matchers when there are sixteen plus assertions, relaxed matching and header checks is stale. Keep each bullet to two or three sentences; the pages hold the detail.
- **The documentation tables** list every published page, grouped by category, with a "What it covers" cell. The cell should name the page's headline capabilities, so a reader can tell whether the page answers their question. When a page gains a capability, extend its cell; when a new page is added, add a row in its category.
- **Skills**: the count and names of the agent skills (`skills/*/SKILL.md`) appear here and in `doc/ai-skills.md`. The script checks the count; check the names yourself.

## doc/Package.Readme.md (the nuget.org page)

This is the first thing a package consumer reads, and it cannot rely on relative links: use absolute `https://github.com/techygarg/ConfIT/...` links.

- Keep it short: the philosophy, a "What It Does" list of **headline** capabilities, one quick look (a small YAML test plus the fixture line), the agent-skills note, and a link to the full documentation.
- The "What It Does" list is the only part that drifts. For each capability in the feature map, ask whether a package consumer deciding whether to adopt ConfIT would care; if yes it belongs here in one line (a headline: assertions beyond equality, retry and polling, mock verification and faults, setup and teardown, generated data, non-JSON bodies). Details do not belong here.
- The count of agent skills must equal the number in `skills/`.

## website/sidebars.js

You own a page's **id** in this file; `confit-website` owns the rest of it (categories, labels, descriptions, order) and everything else under `website/`.

- Hand-curated, one category per concern (see `page-ownership.md`). Every published page is listed by id (the file name without `.md`); `doc-strategy.md` and `Package.Readme.md` are excluded from the build.
- Every category holds at least two docs.
- Adding a page: put its id in the category whose concern it serves, in reading order. The site is built with `onBrokenLinks: 'throw'`, so an unlisted or broken page shows up when the site is built.

## Homepage cards (website/src/components/HomepageFeatures/index.js)

**Owned by `confit-website`.** Do not edit the cards: when a page gained a capability that changes the pitch, write the request (the capability, the card it would earn, why) in `tmp/handoff/website-requests.md`. The text below is the standard `confit-website` applies.

- The cards are the pitch, not the feature list: four rows today (the same test file at both levels, mocks that check how they were called, assertions on what changes, retry for work that settles later), each a title, one or two sentences and an excerpt read from an example file at build time. They change only when the *pitch* changes (a capability a reader would choose ConfIT for, such as retry, that no row mentions).
- Changing the cards needs approval (it is the public face). When you propose a change, give the old and the new text side by side and say which capability earned it.
- Keep the markup pattern already in the file (the `<span className={styles.inlineCode}>` for code words); add an icon only if there is one that fits, otherwise reuse.

## doc/doc-strategy.md

It used to be a status board ("every page is current") and a list of conventions, and it went stale because nothing forced it to be updated. It is now a pointer. Its whole content should be:

```markdown
# Documentation strategy

This file used to track which documents exist and the conventions they follow. Both are now owned by
the `confit-docs` skill (`.claude/skills/confit-docs/`), which finds documentation gaps from the example
suites and the source, and closes them. Ask it to audit, or to document what you just built.

- **What "documented" means, the page-ownership map, templates and writing standards:**
  `.claude/skills/confit-docs/references/`
- **The mechanical checks (links, coverage of the surface, entry points, examples, upgrade notes):**
  `python3 .claude/skills/tools/check-docs.py` (`--map` prints the feature map)
- **Not published:** this file and `Package.Readme.md` are excluded from the website build.
```

Replacing `doc-strategy.md` needs approval, once.

## Upgrade notes (doc/upgrading.md)

Not an entry point in the layout sense, but the reader who matters most to the entry points is the one upgrading. It is linked from the README's "Operations and Extension" table and from the NuGet readme's footer; keep both links.

## Order of work

Pages first, entry points second: a README row that describes a page that has not been updated yet is a promise the page doesn't keep. Then run the script; it fails if you forgot a front door.
