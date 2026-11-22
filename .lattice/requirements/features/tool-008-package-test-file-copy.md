---
feature: Auto-Copy Test Files from the NuGet Package
epic: Reduce Team Friction
status: approved
priority: P0
depends_on: []
personas: [new-adopter, suite-maintainer]
source_docs: [.lattice/insights/must-have-roadmap.md, .lattice/insights/competitive-analysis.md]
---

# [TOOL-008] Auto-Copy Test Files from the NuGet Package

## Problem Statement

A developer adding ConfIT to a test project, and a maintainer adding test files to an existing one, must list every test file, request/response fixture and `suite.config.yaml` in the project file as a `<None Update>` item with `CopyToOutputDirectory`. A file that is not listed is not copied to the output folder, so `dotnet test` finds fewer tests, or none, and reports no error. This "zero tests discovered" trap is the main onboarding failure, and it recurs every time a file is added: `example/User.IntegrationTests` needs 15 entries to run its 29 tests, and the repository ships two validator checks (`tools/check-testcases.py` and `tools/verify-suite.sh`, both reporting unregistered files) because the mistake is that common.

## User / Personas

**new-adopter** — a developer or QA engineer adding ConfIT to a test project for the first time. Has installed the NuGet package and written YAML files, runs `dotnet test` and sees no tests. Cannot tell whether the cause is the files, the folder or the project file.

**suite-maintainer** — owns an existing ConfIT suite. Adds test files, fixtures and body files regularly. Each addition needs a matching project-file edit that is easy to forget and silent when forgotten.

## Scope

**In scope:**
- The `ConfIT` NuGet package ships MSBuild targets in `build/` and `buildTransitive/` (`ConfIT.targets`), which a `PackageReference` consumer receives automatically
- A default copy set, delivered with no project-file entries: files under `TestCase/` (any depth) with extension `.yaml`, `.yml`, `.json` or `.graphql`, plus `suite.config.yaml` in the project root, copied to the output folder at the same relative paths
- The targets handle files the SDK classifies as `None` items and files it classifies as `Content` items
- Existing explicit `<None Update>` entries keep working unchanged
- An opt-out MSBuild property, `ConfITCopyTestFiles` (default `true`; `false` opts out), and a folder-list property, `ConfITTestFolders` (a semicolon-separated list of folder names, default `TestCase`)
- A repeatable pack check, `make pack.check`: it packs a unique prerelease version, builds a committed consumer fixture that sits outside both solutions, asserts the copied files, then purges that version from `~/.nuget/packages`
- `example/User.IntegrationTests` adopts the targets (by explicit import, because a `ProjectReference` does not receive `buildTransitive`) and drops its 15 entries; `example/User.ComponentTests` and `example/User.ComponentTests.AppLauncher` keep explicit entries as the manual pattern
- `tools/check-testcases.py` and `tools/verify-suite.sh` accept either setup
- Documentation in the same change: `doc/suite-setup.md`, `example/README.md` (structural item 4, plus a demo-specific row for the import), the three `SKILL.md` files and the troubleshooting references

**Out of scope:**
- A standalone CLI or `dotnet tool` (TOOL-003, excluded from this run). This feature is the "cheaper first step" the competitive analysis names, not the CLI.
- Generating the fixture, test class or project file for a new project (templates, scaffolding). Only the file-copy part of the onboarding cost is addressed.
- Copying files outside `TestCase/**` and `suite.config.yaml`, such as `appsettings.Tests.json` or a config file with a custom name. Those stay explicit entries.
- Changing which files `TestReader` discovers at run time. It still reads the files in the folder it is given.
- Editing consumers' existing project files automatically. There is no migration step; explicit entries simply remain valid.

## Boundary Conditions

- Only the listed extensions are copied. Other files under `TestCase/` (for example `notes.md`) are not.
- Nested folders such as `TestCase/Request/` and `TestCase/Response/` keep their relative path in the output folder, because `bodyFromFile` and the suite config's folder settings resolve against that layout.
- A file matched by both the targets and an explicit entry is copied once, and the build raises no duplicate-item error.
- A project that references ConfIT with `ProjectReference` (the in-repo example suites) does not receive `buildTransitive` targets and must import the targets file explicitly.
- The behaviour holds for consumer test projects targeting net9.0 or net10.0, on both SDKs in use: the one installed locally and the one CI uses.
- The pack check uses a unique prerelease version on every run, so a stale package left in the local NuGet cache cannot hide a defect.

## Assumptions

- Consumer projects are SDK-style projects that reference ConfIT with `PackageReference`.
- Test files live under a folder named `TestCase`, the convention in the docs, examples and skills. Other layouts use the folder-list property.
- NuGet imports `build/<PackageId>.targets` and `buildTransitive/<PackageId>.targets` automatically for `PackageReference` consumers. This is platform behaviour the feature relies on, not something it implements.
- `~/.nuget/packages` is writable on developer machines and in CI, so the pack check can purge the version it packed.
- `suite.config.yaml` is the conventional config file name, and the one copied by default.

## Scenarios

### Scenario 1: Clean consumer builds with no project-file entries

A project that references only the ConfIT package, with test files under `TestCase/` and a `suite.config.yaml`, finds all of them in the output folder after a build.

**Acceptance Criteria:**
- Given the packed `.nupkg`, when its contents are listed, then `build/ConfIT.targets` and `buildTransitive/ConfIT.targets` are both present
- Given a clean consumer project that references the packed package and declares no `<None>` or `<Content>` entries for test files, when it is built, then every `.yaml`, `.yml`, `.json` and `.graphql` file under `TestCase/`, including `TestCase/Request/` and `TestCase/Response/`, is present in the output folder at the same relative path
- Given the same consumer, when it is built, then `suite.config.yaml` from the project root is present in the output folder
- Given test files that the project's SDK classifies as `None` items and others it classifies as `Content` items, when the project is built, then both kinds are copied
- Given a file with an extension outside the list, such as `TestCase/notes.md`, when the project is built, then that file is not present in the output folder
- Given the pack check is run with the locally installed SDK and with the SDK CI uses, when each run completes, then each finds the same expected files in the output folder

### Scenario 2: Existing and customised setups keep working

A suite that already lists its files, or that wants control over what is copied, is not broken by taking the package update.

**Acceptance Criteria:**
- Given a project that lists a `<None Update>` entry with `CopyToOutputDirectory` for every test file and upgrades to the package that ships the targets, when it builds, then it builds without error and every listed file is present in the output folder
- Given a project that lists some files explicitly and leaves the rest to the targets, when it builds, then all of those files are present in the output folder
- Given a project that sets `ConfITCopyTestFiles` to `false`, when it builds, then no test file is copied except the files the project lists explicitly
- Given a project that sets `ConfITTestFolders` to `Scenarios` only, when it builds, then files under `Scenarios/` with the listed extensions are copied and files under `TestCase/` are not

### Scenario 3: Example suites and validators accept either setup

The in-repo examples demonstrate both patterns, and the two validators stop treating the targets-based pattern as an error.

**Acceptance Criteria:**
- Given `example/User.IntegrationTests` imports the targets and has none of its 15 `<None Update>` entries, when its tests are discovered, then it discovers every test it discovered before this change (29 on `main` at 9280dd1)
- Given `example/User.ComponentTests` and `example/User.ComponentTests.AppLauncher` keep their explicit entries, when `make component` and `make component.applauncher` run, then both pass with their test counts unchanged
- Given one suite with explicit entries and one that relies on the targets, when `tools/check-testcases.py` and `tools/verify-suite.sh` run against each, then both tools report 0 errors for each suite
- Given a suite that relies on the targets and a new test file with no project-file entry, when `tools/check-testcases.py` runs, then it does not report that file or `suite.config.yaml` as unregistered

### Scenario 4: Pack check fails when the package would not deliver files

The pack check is the guard that keeps the packaging from silently regressing back into the zero-tests trap.

**Acceptance Criteria:**
- Given a package that lacks `build/ConfIT.targets` or `buildTransitive/ConfIT.targets`, when `make pack.check` runs, then it exits non-zero and names the missing path
- Given a clean-consumer build that leaves an expected file out of the output folder, when `make pack.check` runs, then it exits non-zero and lists each missing file
- Given any outcome, when `make pack.check` finishes, then the unique prerelease version it packed no longer exists under `~/.nuget/packages`
- Given two runs on an unchanged working tree, when both finish, then both reach the same verdict
- Given the verification gate in `.lattice/verification.yaml`, when it runs, then its `pack` stage invokes `make pack.check`

## Implementation Notes

1. Package content — the package carries the targets, so any `PackageReference` consumer receives the copy behaviour with no action.
2. Default and configurable copy set — the default files and extensions, explicit entries unaffected, plus the opt-out and folder-list properties.
3. Pack check — a repeatable, deterministic proof that a clean consumer works, wired into the verification gate.
4. Example and validator alignment — the integration example adopts the targets, both validators accept either setup, and docs and skills describe both.

## Technical Constraints

- The behaviour ships inside the existing `ConfIT` NuGet package: no new package ID and no new NuGet dependency.
- No runtime code changes. `BaseTest` (both constructors, `Execute`, `Verify`, `SaveApiResponse`), `ResultMatcher.MatchResponseBody` / `MatchResult`, `TestHttpClient`, `TestReader` discovery and the 3-column `(testName, JToken, sourceFile)` test rows are untouched.
- The package and the pack check must work for consumer test projects on net9.0 and net10.0, and the library keeps compiling on both.
- The new MSBuild properties are optional. A project that sets none of them, and a project with explicit entries only, behaves as it does today.
- A `PackageReference` consumer gets the targets from `buildTransitive`; a `ProjectReference` consumer does not. The integration example therefore imports the targets file explicitly.
- The pack check is exposed as `make pack.check` and is the `pack` stage of the verification gate. It packs a unique prerelease version, builds a committed consumer fixture located outside both `src/ConfIT.slnx` and `example/User.sln`, and purges that version from `~/.nuget/packages`.
- `tools/check-testcases.py` and `tools/verify-suite.sh` must report 0 errors on all three example suites in the same change.
- This feature adds no DSL key, so no new YAML example cases apply; the end-to-end proof is the integration example's project file plus the pack check. No existing example expectation is edited.
- Documentation named in Scope is updated in the same change as the behaviour.
- Defer rather than compromise if: a clean consumer still needs per-file entries on either SDK, or the pack check cannot be made deterministic.

## Open Questions

- [x] What are the names of the opt-out and folder-list MSBuild properties? Decision: `ConfITCopyTestFiles` (default `true`) and `ConfITTestFolders` (semicolon-separated, default `TestCase`). Reason: the roadmap requires the two properties without naming them, MSBuild convention is a product prefix, and a consumer-facing name should be settled in the spec rather than decided during implementation. They are documented in `doc/suite-setup.md`.
- [x] Does the folder-list property add to the default `TestCase` folder or replace it? Decision: it replaces it. Reason: an additive list could not express "do not copy `TestCase`", while a replacing list can express both by naming `TestCase` explicitly.
- [x] Is `appsettings.Tests.json` copied by default? Decision: no. Reason: the default set is limited to files ConfIT itself owns (`TestCase/**` and `suite.config.yaml`), as the roadmap states; application-specific files stay explicit.

## Links

- Design: *(link added by design-blueprint when context doc is created)*
- Design override: *(added by design-blueprint — one bullet per field, type, or behavior changed from this spec during design, with the reason; none means L4 contracts are fully consistent with this spec)*
- Design alignment: *(added by design-blueprint when L4 contracts confirmed consistent with this spec and no overrides exist)*
- Roadmap plan: [must-have-roadmap.md](../../insights/must-have-roadmap.md) — section 4, item 4 (TOOL-008); cross-cutting rules in section 3.6
- Competitive analysis: [competitive-analysis.md](../../insights/competitive-analysis.md) — Gap 13 (standalone runner and editor schema); "Next in line: a standalone CLI" names this as the cheaper first step
- Builds on (shipped): [ENV-004 Declarative Suite Configuration](env-004-declarative-suite-bootstrap.md) — `suite.config.yaml` is one of the files this feature copies
- Excluded from this run: TOOL-003 Standalone CLI
- Epic index: [reduce-team-friction.md](../epics/reduce-team-friction.md)
