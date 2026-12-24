# Site anatomy

What each part of `website/` is, what it must say, and **where its truth comes from**. A scoped audit starts here: find what changed, read the surfaces whose source it is.

The site is Docusaurus (classic preset, Node 20). `doc/` is rendered **in place** (`docs.path: '../doc'`, nothing is copied), so there is one source of truth for the pages and the site cannot be edited to disagree with them. Everything below is what the site adds around the pages.

| Surface | File | What it says or does | Truth comes from | Checker covers |
|---|---|---|---|---|
| Doc pages | `doc/*.md` (not under `website/`) | the reference, rendered at `/docs/<file name>` | the code and the example suites (`confit-docs` owns the text) | build, route, search, repo links, images, page heads |
| Excluded pages | `docs.exclude` in the config | `doc-strategy.md` and `Package.Readme.md` stay off the site | n/a: an internal note and the NuGet page | the page set the other checks use |
| Sidebar | `website/sidebars.js` | six hand-curated categories, a generated-index card page each, every category holds two or more docs | which pages exist (`doc/`) and what concern each serves (`confit-docs/references/page-ownership.md`) | ids resolve, no page twice, two or more per category |
| Category descriptions | `link.description` in `sidebars.js` | one sentence on each category's card page: what a reader finds inside | the pages in that category | no (judge: does it still describe its items?) |
| Hero | `src/pages/index.js` `HomepageHeader`, `src/components/HeroSheet` | the tagline (from the config), the sub-headline, the install line, the two buttons, and a real example test with its console output (read from `example/`, so a moved marker fails the build) | `README.md` and `doc/Package.Readme.md` opening, `ConfIT.csproj` `<Description>` | no (judge) |
| Homepage rows | `src/components/HomepageFeatures/index.js` | the pitch in four rows, each a sentence beside a real excerpt of an example file (`src/lib/excerpt.js`) | the capability list (`check-docs.py --map`); the pitch changes only when the pitch does | no (judge) |
| Homepage meta | `<Layout title description>` in `index.js` | the `<title>` and description search engines show | the same as the hero | the `<title>` and description exist |
| How it runs | `src/components/HowItRuns/` | an SVG diagram of a test file flowing into an HTTP call and a response match, with the extract-and-inject loop back to the next test | the order a test runs in (`doc/test-execution-flow.md`) | no (judge) |
| Story page | `src/pages/story.js` | "Why I built ConfIT": the author's account | the author; it is a personal page, not a spec | repo links, counts |
| Creator note | `src/components/CreatorNote/` | a short pointer to the story | the story page | no |
| NuGet downloads | `src/components/NugetDownloads/` | live download count from the NuGet search API; renders nothing if the call fails | nuget.org, package id from `ConfIT.csproj` | package id matches |
| Navbar and footer | `themeConfig` in the config | Docs, NuGet and GitHub links; footer: two doc links, the project links | the real URLs; the footer's two doc links should be the two pages a newcomer needs first | links resolve in the build; repo links exist |
| Search | the `@easyops-cn/docusaurus-search-local` plugin | an offline index built from `../doc` | the plugin's `docsDir` must stay `['../doc']` | every published page is in the index |
| Repo-link rewriting | `src/remark/rewrite-repo-links.js` | rewrites links that leave `doc/` (`../example/...`) to github.com blob/tree URLs at build time | the repository layout | the build prints a warning for a link to a path that is gone; the checker turns it into an error |
| Look | `src/css/custom.css`, `*.module.css`, `static/img/` | palette (`--confit-*`), type (Archivo, IBM Plex), logo, favicon | the brand; it is the author's choice | no (judge) |
| Deploy | `.github/workflows/deploy-docs.yml` (not under `website/`) | builds and publishes to GitHub Pages on a push to `main` that touches `website/**` or `doc/**` | n/a | `--live`: the last run succeeded; the live pages equal the build |
| PR build | `.github/workflows/website-build.yml` | builds the site on every pull request | n/a | n/a |

## What a change makes you re-read

| Changed | Re-read |
|---|---|
| A doc page added, renamed, split or removed | the sidebar (id, category, order), the category description, the footer's doc links, the README tables (`confit-docs`), the homepage buttons that link a page |
| A capability added (a DSL key, matcher, setting) | the homepage cards (does the pitch still hold?), the hero sub-headline, the category description of the page that owns it |
| The agent skills added or removed | any "N skills" on the site (the checker), the Operations & Extension description |
| A release | the NuGet link and version claims, the hero, `upgrading.md`'s rendering, the live site (`--live`) |
| `website/package.json` or the lock file changed (a Dependabot PR) | the build and the built output; open two pages, one with a diagram or code block |
| Anything in `doc/` that links outside `doc/` | the rewritten links (the checker's link and build checks) |
| The tagline, the package description or the positioning | the config `tagline`, the hero, the `<Layout>` description, the story's opening, `README.md` (`confit-docs`) |

## Known facts that explain what you will see

- The site builds with `onBrokenLinks: 'throw'`: a broken link between pages fails the build. The rewriter's warning for a missing repository path does **not** fail it; the checker does.
- Docusaurus gives a doc its meta description from the first paragraph unless the front matter sets one. A page whose first paragraph is a list or a code block gets a poor one: that is a docs fix (`description:` front matter), handed to `confit-docs`.
- The homepage `<title>` is the tagline from the config (`index.js` passes it to `<Layout>`); a page title is `<page> | ConfIT`.
- The site is English only, one version, no blog. Versioned docs and i18n are decisions, not drift.
