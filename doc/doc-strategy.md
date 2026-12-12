# Documentation strategy

This file used to track which documents exist and the conventions they follow. Both are now owned by
the `confit-docs` skill (`.claude/skills/confit-docs/`), which finds documentation gaps from the example
suites and the source, and closes them. Ask it to audit, or to document what you just built.

- **What "documented" means, the page-ownership map, templates and writing standards:**
  `.claude/skills/confit-docs/references/`
- **The mechanical checks (links, coverage of the surface, entry points, examples, upgrade notes):**
  `python3 .claude/skills/tools/check-docs.py` or `make docs.check` (`--map` prints the feature map)
- **Not published:** this file and `Package.Readme.md` are excluded from the website build.
