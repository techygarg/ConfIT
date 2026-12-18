# Audit checklist

The checker proves the mechanical part. This is the part it cannot see: whether the site *says the right thing*, and where it could be better. Read the **source of the surface, then its truth, then the built page**; mark each question OK, a finding, or N/A with a reason.

## A. Does the site say what the library and the docs say?

**The hero and the page meta** (`src/pages/index.js`)
- Does the sub-headline describe what ConfIT does *today*? Compare it with the first paragraph of `README.md` and the `<Description>` in `src/ConfIT/ConfIT.csproj`. Capabilities the headline lists must exist; capabilities that now define the library (retry, mock verification, faults, setup and teardown, assertion expressions, generated data) should not be absent from a sentence that claims to list what ConfIT handles.
- Does the `<Layout description>` say the same thing, in one sentence a search result can use?
- Do the two buttons go where a newcomer should go (`Get Started` to the first page; GitHub)?

**The homepage cards** (`HomepageFeatures`)
- Run `python3 .claude/skills/tools/check-docs.py --map`. For each card, is every capability it names real? For each *headline* capability in the map, is it covered by a card or by the hero? The cards are the pitch, not the list: three or four of them, one or two sentences each. A card that lists three matchers when there are sixteen plus assertions undersells the library; say so and propose text.
- Changing a card needs approval. Put the old and the new text side by side and name the capability that earned the change.

**The sidebar and its category descriptions** (`sidebars.js`)
- `python3 .claude/skills/tools/check-website.py --inventory`: is every page in the category a reader would look in? Would a newcomer find "Get Started" first? Is the reading order inside a category the order of need (the guide a newcomer wants before the reference they rarely do)?
- Does each category's `description` still describe its items? A description that names a page that moved, or omits one that arrived, is stale.

**The footer and the navbar** (the config)
- Do the footer's two doc links point at the two pages a newcomer needs first? Are Changelog, License, NuGet and GitHub still the right URLs (the checker proves the repository ones exist; you judge whether they are the right ones)?
- Is there a link to `upgrading` for the reader who matters most to a release? (`confit-docs` treats it as an entry point; the site should reach it in two clicks.)

**The story page and the creator note**
- It is the author's account: do not rewrite it. Check only that the facts it states (the library name, what it does, a link) are still true. A claim about the library that has since changed is a finding for the user to decide.

**Numbers and names**
- Counts the checker cannot find: "N matchers", "N operators", a version number, a framework list (`net9.0`/`net10.0` against `ConfIT.csproj`). Grep `website/src` and the config for digits and for the words `matchers`, `operators`, `frameworks`, `version`.

## B. Is what is deployed what is in `main`?

- `--live`: the last Deploy Docs run on `main` succeeded, and the live sitemap equals the local build. A difference means a failed deploy, a deploy still queued, or a page deleted on the live site that is still served.
- The deploy runs only when `website/**`, `doc/**` or the workflow changed on `main`. A change elsewhere that the site reads (the csproj description, a skill count) does not redeploy it; say so when a finding depends on one.

## C. Opportunities: how it could be better

An opportunity is a proposal, never an edit. Give the evidence (what you saw on the built page or in the data), the proposal, and the cost (a line, a file, a design decision). Look through these lenses; most audits will find two or three, not ten.

| Lens | Ask | Typical finding |
|---|---|---|
| **Findability** | What does a search result for the homepage and for each page say? Does search find a page by the words a reader would type (a DSL key, an error message)? | homepage `<title>` is only the site name; pages whose first paragraph is a code block get a poor description (docs request: `description:` front matter) |
| **First impression** | In ten seconds, does the homepage say what ConfIT is, who it is for, and show one real test? | a hero with no example; a sample test above the fold would beat three cards |
| **Navigation** | Can a newcomer reach "install it" and "my first test" in one click? Does a reader landing on a deep page know where they are? | no install snippet on the homepage; the longest pages (over 500 lines) with no table of contents depth |
| **Reading experience** | Do code blocks, tables, diagrams and admonitions render well on the built page, in both colour modes and on a phone? | a table that scrolls off a narrow screen; a diagram with no alt text; Mermaid blocks that the site does not render |
| **Accessibility** | Contrast of the palette against both colour modes, alt text on images, a visible focus ring, heading order, the decorative SVGs marked `aria-hidden` | an image with no alt; `h1` count; low-contrast muted text |
| **Trust and freshness** | Does the reader see which version the docs are for, when the last release was, and that the project is alive? | no version or release shown; a download count that renders nothing when the API fails and leaves a gap |
| **Maintenance** | What will rot first? What does a contributor have to remember? | a hard-coded count; a card that duplicates the README; an image nothing uses; an external font host the site depends on (Google Fonts) |
| **Performance and privacy** | What does the first load fetch from other hosts? | two Google Fonts requests; a client-side call to the NuGet API on every homepage view |

Every opportunity goes in the report's opportunities section with a cost: **S** (one edit in a surface this skill owns), **M** (several files or a new component), **L** (a design decision or a new dependency). Do not start one without approval, and do not list a lens you did not look at: say "not looked at" instead.

## D. When the audit is clean

A clean audit is a finding too: say what you proved (the checker's counts, the pages you read on the built site, the live comparison) and what you did not look at. Do not invent findings to fill the report.
