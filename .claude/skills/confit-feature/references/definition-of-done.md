# Closing a feature

## The order, with a proof for each step

| # | Step | Proof to show |
|---|---|---|
| 1 | Footprint approved (`tmp/feature/<id>/footprint.md`) | the file, every line DO or N/A with a reason |
| 2 | Spec and context doc under `.lattice/` | the two files, design approved |
| 3 | Code and unit tests, net9.0 and net10.0 | `make unit` green on both; the negative path in a pipeline-harness test |
| 3b | Capability manifest entry or exception | `make examples.check` reports no manifest error |
| 4 | Examples (`confit-examples`) | `make component`, `make component.applauncher` and `make integration` counts only grew; a red proof for each new example; `make examples.check` lists no gap for this capability |
| 5 | The code-reading checks | `make skills` ok on all three suites |
| 6 | Shipped skills' references | the lines that stated a limitation, changed |
| 7 | Documentation (`confit-docs`, scoped to the capability) | `make docs.check` 0 errors; its gap list for the capability empty; the site builds if a page, sidebar entry or homepage card changed |
| 8 | `CHANGELOG.md` and `CLAUDE.md` | the notes; an upgrade entry when the change breaks, changes behaviour or needs action |
| 9 | Footprint check | the output below: every DO touched, every N/A still true |
| 10 | The gate and a review | `bash .lattice/scripts/run-verification.sh .lattice/verification.yaml` all stages passed; a review with its findings handled |

## The footprint check

From the repository root, over everything the feature changed (committed, modified and new files). It prints what was touched; compare it with the footprint, line by line. It decides nothing.

```bash
base=$(git merge-base HEAD main)                      # or the commit before the feature
{ git diff --name-only "$base"; git ls-files --others --exclude-standard; } | sort -u > /tmp/feature-files.txt
check() { if grep -Eq "$2" /tmp/feature-files.txt; then echo "TOUCHED      $1"; else echo "not touched  $1"; fi; }
check "pipeline (BaseTest, ExecutionPlan)"  '^src/ConfIT/(BaseTest\.cs|Runner/ExecutionPlan\.cs)'
check "model"                               '^src/ConfIT/Model/'
check "reader / hydration"                  '^src/ConfIT/Reader/'
check "variables"                           '^src/ConfIT/Variable/'
check "matching / verification"             '^src/ConfIT/Matching/'
check "runner (http, mock, boot)"           '^src/ConfIT/Runner/'
check "suite configuration"                 '^src/ConfIT/(Config/|SuiteBootstrapper|TestSuiteContext)'
check "unit tests"                          '^test/ConfIT\.UnitTest/'
check "example YAML: component"             '^example/User\.ComponentTests/TestCase/'
check "example YAML: integration"           '^example/User\.IntegrationTests/TestCase/'
check "example YAML: AppLauncher"           '^example/User\.ComponentTests\.AppLauncher/TestCase/'
check "example csproj / suite.config"       '^example/[^/]+/(.*\.csproj|suite\.config\.yaml)$'
check "example service"                     '^example/(User\.Api|JustAnotherService)/'
check "tools/check-testcases.py"            '^tools/check-testcases\.py'
check "shipped skills"                      '^skills/'
check "doc: any page"                       '^doc/[A-Za-z.-]+\.md$'
check "doc: failure-output"                 '^doc/failure-output\.md'
check "doc: test-execution-flow"            '^doc/test-execution-flow\.md'
check "doc: filtering / depends / AppLauncher" '^doc/(test-filtering|test-dependency-graph|app-launcher)\.md'
check "doc: upgrading"                      '^doc/upgrading\.md'
check "NuGet readme"                        '^doc/Package\.Readme\.md'
check "README.md"                           '^README\.md'
check "website sidebar / homepage"          '^website/'
check "CHANGELOG.md"                        '^CHANGELOG\.md'
check "CLAUDE.md"                           '^CLAUDE\.md'
check "capability manifest"                  '^tools/capabilities\.yaml$'
check ".lattice spec and context"           '^\.lattice/(requirements|context)/'
```

"doc: any page" matches every `doc/*.md`, so read it together with the specific doc lines under it.

## The commit

One commit per feature, only when the user asks: `type(scope): summary [ID]` (`feat`, `fix`, `fix!` for a break), a body that says why and what and the compatibility notes, and the attribution lines the session asks for. Example subject: `fix(deps)!: drop FluentAssertions; report every verification failure [FIX-003]`.

## The report

- The footprint with each line's final state (touched, or N/A and why), and any N/A you changed your mind about.
- The proofs from the table above, with counts.
- What was not run or not verified, and the learning candidates (reported, not written anywhere).
- Left for the maintainer: the version, the tag, the push.
