# Touchpoints: where a change has to reach

Read this to classify a change and write its footprint. The first table is measured, not remembered; the rest says what each class owes.

## What 14 features actually touched

Measured on 2026-11-24 over the 14 must-have feature commits (`8a45fd8` to `8883e4d`: FIX-001, FIX-002, FLOW-005, FIX-003, TOOL-008, ASSERT-006, ASSERT-010, ASSERT-007, ASSERT-008, ASSERT-009, FLOW-003, FLOW-006, MOCK-001, MOCK-002) with `git show --name-only`. A feature touched between 17 and 37 files.

| Touchpoint | Touched by (of 14) |
|---|---|
| Unit tests (`test/ConfIT.UnitTest`) | 13 |
| `BaseTest` pipeline order or `ExecutionPlan` | 12 |
| Example `.csproj` or `suite.config.yaml` | 12 |
| Example YAML, component suite | 11 |
| `tools/check-testcases.py` | 11 |
| Shipped skills (`skills/**`) | 11 |
| Model (the DSL data classes) | 10 |
| Example YAML, integration suite | 9 |
| Runner (http, mock, boot) | 7 |
| Example service (`User.Api`, `JustAnotherService`) | 7 |
| Matching and verification | 6 |
| Variable injection and extraction | 5 |
| Reader (load, hydrate) | 3 |
| Suite configuration (`Config/`, bootstrapper) | 3 |
| Example YAML, AppLauncher suite | 2 (the two mock features) |
| `CHANGELOG.md`, `CLAUDE.md`, a feature doc page, the `.lattice` spec and context doc | 14 |
| `doc/test-execution-flow.md` | 9 |
| `doc/test-file-format.md` | 9 |
| `doc/failure-output.md` | 7 |
| `doc/suite-setup.md` | 5 |
| `doc/matchers-and-patterns.md` | 4 |
| `doc/extending-confit.md`, `doc/mock-interactions.md` | 2 each |
| **`doc/Package.Readme.md` (the NuGet readme)** | **0** |
| **`website/` (sidebar, homepage cards)** | **0** |
| **`README.md`** | **1** |
| **`doc/test-filtering.md`, `doc/test-dependency-graph.md`, `doc/app-launcher.md`** | **0** |

Rerun it when the table feels old: `for c in $(git log --format=%h <first>^..<last>); do git show --name-only --format= $c; done | sort | uniq -c | sort -rn`.

**The bold rows are the point.** Every one of them was later found stale or silent by the docs audit: a NuGet readme that said two agent skills and listed three matchers, no upgrade page for the CHANGELOG's compatibility notes, filtering, `depends:` and AppLauncher pages that said nothing about teardown steps, suite hooks and retry. The examples audit found the same pattern in the examples: `redactHeaders`, `operationName`, command-mode `env`, and several matchers had a feature and no example. Features that change failure output touched `doc/failure-output.md` 7 times in 14, and features that change the pipeline order touched `doc/test-execution-flow.md` 9 times in 12.

## What each class owes

Mark every line DO or N/A in the footprint. N/A needs a reason from the last section.

**A. New key, value, matcher, operator, generator, fault or config setting**
1. Model or config property, or an entry in the `["name"] =` vocabulary dictionary (`SemanticMatcher`, `AssertionOperators`, `MatchSettings`, `ValueGenerators`, `MockFault`), or a case of the `"GET" =>` switch in `RequestMethod`: `tools/check-testcases.py` reads these (the property names from `Model/` and `Config/`), so a name added anywhere else is invisible to it. The rules it repeats (`ExecutionPlan`, `CallChecker`, `MockResponseRules`, `MockInteractionRules`) are written out in the tool and its tests: change both.
2. A capability with no name in `src/` (a syntax, a behaviour): the scan cannot see it, so plan its example and its doc page by hand, and list it in `.claude/skills/confit-examples/references/known-gaps.md` if the example comes later. A plain new name needs nothing: the scan finds it and `make examples.check` lists it until an example shows it.
3. Hydration and injection if the value can contain `{{variables}}`; the pipeline step that uses it; the failure message when it fails.
4. Unit tests: the rule, and its negative path in the pipeline harness.
5. Examples that bite: component and integration for a response, matcher, variable or lifecycle feature; component and AppLauncher for a mock feature (integration has no mocks); the AppLauncher suite for a command-mode key; a suite for any other config key. A new value of an existing key gets one too.
6. `make skills`: `tools/check-testcases.py` must accept the new key and reject a misuse; teach it when it does not.
7. Shipped skills (`skills/**`): any reference line that says the capability does not exist or lists the old vocabulary.
8. Documentation: the owner page, with a live example link; the entry points (README feature bullets and tables, NuGet readme capability bullets, sidebar for a new page); each interacting capability's page.
9. The website (`confit-website`, scoped audit after the docs): homepage cards and hero when the capability list changes the pitch, category descriptions, then `make website.check`.
10. `CHANGELOG.md` (Added), `CLAUDE.md` DSL notes, the spec and the context doc.

**B. Behaviour change to an existing capability** (everything in A that applies, plus)
1. An upgrade entry: a `Breaking`, `Behaviour change` or `Compatibility` note in the CHANGELOG and its entry in `doc/upgrading.md` (who is affected, what to do). The version number is not yours to choose.
2. Existing example expectations that relied on the old behaviour: update them in the feature's own commit and list them in the report. Never loosen one to get green.
3. Every doc sentence that states the old behaviour (`grep` the old wording across `doc/`, `README.md`, `skills/`, `CLAUDE.md`), and every quoted message whose text changed.

**C. New extension point or public API**
1. The overload-only rule: a public API gains overloads, never optional parameters; `BaseTest`'s constructors and protected virtuals stay.
2. `doc/extending-confit.md`, and the example fixtures if the wiring changes (`example/*/TestSuiteFixture*`, the `UserComponentTests` classes).
3. The shipped skills' fixture and wiring references.

**D. Packaging, build or tooling**
1. `make pack.check` (`tools/pack-check.sh`: what the package lists and ships, a clean consumer build).
2. `doc/suite-setup.md` and the three shipped skills if the consumer's setup changes.

## Allowed N/A reasons

Write the reason next to the line. Anything else is a DO.

- **No DSL surface**: a dependency swap or a packaging change has no example (FIX-003, TOOL-008).
- **Cannot pass as an example**: failure output and diagnostics (ASSERT-010). The example suites must pass, so pin the message with a unit test and link it as `📄 Pinned by:`.
- **Mock-only**: no integration example, because integration has no mocks by design; component and AppLauncher stay required.
- **Command-mode only**: no component example.
- **Not injectable**: the value is a plain number or fixed word validated when the test starts, like `timeoutMs` and `attempts`, so there is no hydration or injection step.
- **Not a headline capability**: a single key or value needs its keyword in the existing README row (a DO) but no new bullet in the NuGet readme and no homepage-card change.
- **Internal, no user-visible change**: no docs page and no entry point; the CHANGELOG decides whether it still gets a line.
- **No interaction**: for a cross-cutting page, name the page and say why the capability does not meet it (for example, "teardown steps skip filters: `test-filtering.md` needs a sentence" is a DO, not an N/A).

Not allowed: "not needed", "later", "docs will follow", "the example is covered by another one" without naming the example that fails if this capability breaks.
