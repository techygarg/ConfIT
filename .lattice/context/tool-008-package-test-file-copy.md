---
feature: Auto-Copy Test Files from the NuGet Package
requirement_doc: .lattice/requirements/features/tool-008-package-test-file-copy.md
created: 2026-11-23
status: complete
---

# TOOL-008 — Auto-Copy Test Files from the NuGet Package

> The `ConfIT` package ships MSBuild targets (`build/` and `buildTransitive/`) that copy `TestCase/**` (`.yaml`, `.yml`, `.json`, `.graphql`) and `suite.config.yaml` to the output folder, so a project that references the package needs no `<None Update>` entries. A pack check builds a clean consumer against the packed package to prove it.

Plan: `.lattice/insights/must-have-roadmap.md` §4 item 4 (feature flow, §3.7); cross-cutting rules in §3.6. Architecture rules: `.lattice/insights/architecture.md` "Recommended Direction" — no runtime code changes here, so the pipeline and the layer rules are untouched; this feature is build and packaging only.

## Design: Level 1 -- Capabilities

Taken from [tool-008-package-test-file-copy.md](../requirements/features/tool-008-package-test-file-copy.md). Not re-walked.

## Design: Level 2 -- Components

| Component | Status | Location | Responsibility | Maps to existing |
|---|---|---|---|---|
| `ConfIT.targets` | new | `src/ConfIT/build/ConfIT.targets` | The copy rules: two properties, the default folder and extension set, and the item updates | the package has no MSBuild content today |
| Package content | modified | `src/ConfIT/ConfIT.csproj` | Packs that one file to `build/` and `buildTransitive/` | existing project file |
| Consumer fixture | new | `test/PackCheck/Consumer/` | A committed, minimal consumer project (net9.0 and net10.0) with test files of every kind the rules touch, outside both solutions | none |
| `check-package.sh` | modified | `tools/check-package.sh` | Also asserts the package contains named entries (`--require`), as well as listing no forbidden dependency | FIX-003's script |
| `pack-check.sh` | new | `tools/pack-check.sh` | Runs the whole check: unique version, pack, package assertions, consumer builds in each variant, file-set assertions, purge | `make pack.check` from FIX-003, which now calls this |
| Integration example | modified | `example/User.IntegrationTests/User.IntegrationTests.csproj` | Imports the targets and drops its explicit `<None Update>` entries | existing project file |
| Validators | modified | `tools/check-testcases.py`, `tools/verify-suite.sh` | Treat files the targets cover as registered | their csproj-registration checks |
| Docs and skills | modified | `doc/suite-setup.md`, `example/README.md`, the three `SKILL.md` files and the troubleshooting references | Describe both setups | — |

Challenged and rejected:
- A separate NuGet package for the targets: the spec ties the behaviour to the existing `ConfIT` package and a new ID would split the install step.
- A runtime change (`TestReader` copying or locating files itself): the spec keeps discovery unchanged; the problem is the build output, which only the build can fix.
- Folding the consumer checks into `check-package.sh`: that script is a pure assertion on one `.nupkg` and stays testable on its own; the orchestration (pack, build, purge) is a different job.
- A `Content`-only or `None`-only rule: the SDK classifies by project type (the Web SDK makes `.json` files `Content`), so both are updated.

```mermaid
graph TD
    Makefile -->|make pack.check| PackCheck[tools/pack-check.sh]
    PackCheck -->|dotnet pack| Csproj[ConfIT.csproj]
    Csproj -->|packs| Targets[build/ConfIT.targets]
    PackCheck --> CheckPackage[tools/check-package.sh]
    PackCheck --> Fixture[test/PackCheck/Consumer]
    Fixture -->|PackageReference| Targets
    IntegrationExample[User.IntegrationTests] -->|Import| Targets
    Validators -->|read| IntegrationExample
```

The domain-driven-design atom does not apply (no domain code). Dependency direction: nothing in `src/` depends on the tools or the fixture; the fixture and the example depend on the targets file, never the reverse.

## Design: Level 3 -- Interactions

**Build of a consumer project**

1. The SDK declares its default `None` (and, for the Web SDK, `Content`) items from globs in the project directory.
2. `ConfIT.targets` is imported after the project body (NuGet `buildTransitive` for a `PackageReference`; an explicit `Import` for a `ProjectReference`).
3. Unless `ConfITCopyTestFiles` is `false`, it lists the existing files under each folder of `ConfITTestFolders` with the four extensions, plus `suite.config.yaml` in the project directory.
4. For each listed file it updates the matching `None` and `Content` item: `CopyToOutputDirectory` becomes `PreserveNewest` only when the item has none yet, so an explicit entry keeps its own setting and nothing is declared twice.
5. The SDK's normal copy step puts those files in the output folder at their relative paths.

**Pack check**

```mermaid
sequenceDiagram
    participant M as make pack.check
    participant P as pack-check.sh
    participant C as check-package.sh
    participant B as dotnet
    M->>P: run from the repository root
    P->>P: version = 0.0.0-packcheck.{epoch}.{pid}; work dir; trap = purge and clean up
    P->>B: pack ConfIT.csproj -p:Version=version
    P->>C: package dir, forbid FluentAssertions, require build/ and buildTransitive/ targets
    C-->>P: exit 0, or 1 naming each problem
    P->>B: restore the fixture copy from the local package source only
    loop each variant: default, opt-out, folder list
        P->>B: build the fixture (all target frameworks) into its own output folder
        P->>P: compare the files found with the variant's expected set, per framework
    end
    P-->>M: exit 0; or 1 listing each missing or unexpected file; 2 when it could not run
    P->>P: purge version from the global packages folder
```

Rules the flows encode:
- **One version per run, purged on every exit.** The trap runs on success, failure and interrupt, so a stale package never hides a defect and the cache is left as it was.
- **Restore reads only the local package source.** The fixture adds no dependency of its own; ConfIT's dependencies are already in the global packages folder from the build that precedes the pack. This keeps the check offline-safe and deterministic.
- **The SDK is the one `dotnet` resolves**, or a pinned one when `PACK_CHECK_SDK` is set (a `global.json` in the temporary consumer). CI uses 10.0, a developer machine may default to 11; both are run before the feature is committed.
- **Expected sets are compared per target framework** (net9.0 and net10.0) so a framework-specific gap shows.
- **Unexpected files fail the check too**: `notes.md`, a folder that is not listed and `appsettings.Tests.json` must not appear.
- The integration example's tests are the end-to-end proof for a real suite: its test count must not fall.

## Design: Level 4 -- Contracts

MSBuild surface (`ConfIT.targets`):

```xml
<!-- Properties; both optional -->
ConfITCopyTestFiles   default "true"; only the value "false" opts out
ConfITTestFolders     default "TestCase"; semicolon-separated folder names relative to the project directory;
                      replaces the default (name TestCase in the list to keep it)

<!-- Files selected: for each folder F, F/**/*.yaml, F/**/*.yml, F/**/*.json, F/**/*.graphql,
     plus suite.config.yaml in the project directory. Nothing else is selected. -->
<!-- Effect: every selected file that the SDK made a None or Content item gets
     CopyToOutputDirectory=PreserveNewest unless it already has a CopyToOutputDirectory. -->
```

Package: `build/ConfIT.targets` and `buildTransitive/ConfIT.targets`, the same file.

Scripts:

```
tools/check-package.sh <directory> [--forbid <package-id>]... [--require <entry>]...
    <directory> holds exactly one .nupkg. With no --forbid it forbids FluentAssertions.
    --require <entry>: the package must contain that path (e.g. build/ConfIT.targets).
    exit 0 clean | 1 a forbidden dependency is listed or a required entry is missing (each named) | 2 unreadable

tools/pack-check.sh
    env PACK_CHECK_SDK   optional SDK version to pin in the temporary consumer
    exit 0 | 1 an assertion failed (every missing or unexpected file listed) | 2 the check could not run
```

Fixture (`test/PackCheck/Consumer/`): `Consumer.csproj` references `ConfIT` at `$(ConfITPackageVersion)` (supplied by the script) and declares `TestCase/explicit.yaml` with an explicit `CopyToOutputDirectory=Always` entry and `TestCase/content.yaml` as a `Content` item; files `TestCase/{a.yaml,b.yml,c.json,d.graphql,notes.md}`, `TestCase/Request/body.json`, `TestCase/Response/expected.json`, `Scenarios/s1.yaml`, `suite.config.yaml`, `appsettings.Tests.json`.

| Variant | Properties | Expected in the output folder (of the fixture's files) |
|---|---|---|
| default | none | `suite.config.yaml`; `TestCase/{a.yaml,b.yml,c.json,d.graphql,content.yaml,explicit.yaml}`; `TestCase/Request/body.json`; `TestCase/Response/expected.json` |
| opt-out | `ConfITCopyTestFiles=false` | `TestCase/explicit.yaml` only |
| folder list | `ConfITTestFolders=Scenarios` | `Scenarios/s1.yaml`; `suite.config.yaml`; `TestCase/explicit.yaml` |

Validators: a project is "covered by the targets" when its `.csproj` imports a file named `ConfIT.targets`, or has a `PackageReference` to `ConfIT`, and does not set `ConfITCopyTestFiles` to `false`. A file is then registered when it is `suite.config.yaml` in the project directory or sits under one of the folders (`ConfITTestFolders` when the project sets it, otherwise `TestCase`) with one of the four extensions. Explicit `<None Update>` entries are checked as before.

Integration example: one `<Import Project="..\..\src\ConfIT\build\ConfIT.targets" />` after its item groups; its 15 `<None Update>` entries are removed; it discovers the same tests as before (42, then the `rerunnable` pass).

Every Level 3 interaction maps to a Level 4 interface: the build flow to the targets contract; the pack check to `pack-check.sh` and `check-package.sh`; the validator behaviour to the covered-project rule. Every interface is owned by one Level 2 component.

## Design Summary

**Components and locations:** `src/ConfIT/build/ConfIT.targets` (new) packed by `ConfIT.csproj` to `build/` and `buildTransitive/`; `test/PackCheck/Consumer/` (new fixture); `tools/pack-check.sh` (new), `tools/check-package.sh` (`--forbid`, `--require`); `make pack.check` calls `pack-check.sh`; `User.IntegrationTests` imports the targets; both validators accept the targets-based setup.

**Key contracts:** the two properties and the selected file set; the package entries; the exit codes of both scripts; the per-variant expected sets.

**Architectural constraints:** no runtime code changes; no new package or NuGet dependency; explicit entries keep working and win; the check restores from the packed source only; the version is unique per run and purged.

**Domain model decisions:** none.

**Requirement drift check:** L4 consistent with requirement spec — no overrides. (`make pack.check` and its gate stage already exist from FIX-003; this feature extends them, as the spec's Technical Constraints describe.)

**Design status: Approved — ready for implementation**

## Decisions Log

<!-- Add new at bottom. Never remove. -->

| Date | Decision | Reasoning | Alternatives Considered |
|------|----------|-----------|------------------------|
| 2026-11-23 | [Entry] Start at Level 2 — Level 1 is the linked spec; the user delegated decisions, so the run policy stands in for the gates. | Run policy and the user's instruction to proceed unattended. | A capabilities walk-through (the spec already fixes them). |
| 2026-11-23 | [Level 2] The copy rules are item `Update`s on the files the SDK already declares, never `Include`s. | An `Include` of a file the SDK's default glob already declares raises a duplicate-item error; `Update` cannot duplicate. Prototyped before the design was fixed: nested `Request/` and `Response/` folders keep their paths, a `Content` file is copied, `notes.md` is not, an explicit `Always` entry keeps `Always`, the opt-out and the folder-list property behave as the spec says. | `Include` with a `Remove` of the default (fragile ordering). |
| 2026-11-23 | [Level 2] `CopyToOutputDirectory` is set to `PreserveNewest` only when the item has none. | An explicit entry keeps its own value (`Always` in the examples); the default avoids rewriting unchanged files on every build. | `Always` for everything (rewrites files every build); overwrite explicit entries (surprising). |
| 2026-11-23 | [Level 2] The rules depend on the SDK's default item globs. A project with `EnableDefaultItems` or `EnableDefaultNoneItems` set to `false` gets no automatic copy and keeps listing files explicitly. Documented, not worked around. | Handling it would mean `Include`-ing files, which brings back the duplicate-item risk the design avoids; the case is rare in test projects. | Detect the property and `Include` (complexity for a rare case). |
| 2026-11-23 | [Level 2] The orchestration is a new `tools/pack-check.sh`; `check-package.sh` stays a pure assertion on one package and gains `--forbid` and `--require`. | One job per script; FIX-003's script is one commit old and used only by the Makefile target, which now calls `pack-check.sh`. | One growing script. |
| 2026-11-23 | [Level 3] The consumer restores from the packed package source only. | ConfIT's dependencies are already in the global packages folder from the build that precedes the pack, so the check needs no network and cannot be broken by a source that is down. If a dependency is not cached the restore fails loudly. | Both the local source and nuget.org (fails when nuget.org is unreachable). |
| 2026-11-23 | [Level 3] SDK coverage is `PACK_CHECK_SDK` (a pinned `global.json` in the temporary consumer); the script itself runs once. | The spec asks for the local SDK and the one CI uses. A script that tried several SDKs would make the verdict depend on what is installed. I ran both before committing (result in the Verification section). | Loop over every installed SDK (non-deterministic across machines). |
| 2026-11-23 | [Level 3] The check builds three variants in one restore, each into its own output folder. | Opt-out and folder list are the spec's two switches; one restore keeps the check to seconds. | A fixture per variant. |
| 2026-11-23 | [Level 4] Folder names in `ConfITTestFolders` are relative to the project directory and replace the default, as the spec decided; `suite.config.yaml` is still copied whatever the list says. | A folder list is about test files; the config file is not in a folder. The opt-out switch is the way to stop it. | Treat `suite.config.yaml` as part of the default folder (makes the folder list drop the config). |
| 2026-11-23 | Design approved at Level 4. Status set to approved — ready for implementation. | — | — |
| 2026-11-23 | [Implementation] The pack check's work directory is resolved to its physical path (`pwd -P`). | Found by running it: on macOS `mktemp -d` returns a path under the `/var` symlink, and MSBuild then loses the folder part of every globbed item, so the SDK copied every test file flat into the output root — even an explicit `<None Update>` entry, and with no ConfIT package involved at all (reproduced with a plain project). It is MSBuild behaviour, not the targets; a one-line troubleshooting note covers a consumer whose project sits behind a symlink. | Ignore symlinked temp dirs (the check would fail on every Mac). |
| 2026-11-23 | [Implementation] The consumer's target frameworks are read from `src/ConfIT/ConfIT.csproj` and written into the temporary copy of `Consumer.csproj`; the committed fixture keeps `net9.0;net10.0` only so it opens as a project. | Review warning: CLAUDE.md says the tools read supported frameworks from `src/` rather than hardcoding them. | A list in the script (drifts when a framework is added). |
| 2026-11-23 | [Implementation] The script exits 2 when it cannot find the global NuGet packages folder, instead of skipping the purge. | Review warning: a changed `dotnet nuget locals` output format would otherwise leave every packed version in the cache without a word. | Purge best-effort (silent leak). |
| 2026-11-23 | [Implementation] Proof, not just a green run: (1) integration example on a clean output folder — without the `Import`, no `TestCase` folder is produced (the zero-tests trap, `DirectoryNotFoundException`); with it, 42 tests plus the rerun pass; (2) the pack check fails naming `TestCase/d.graphql` when `.graphql` is dropped from the targets; (3) it fails naming both `build/` and `buildTransitive/` entries and every missing file when the package lacks the targets; (4) it passes on SDK 11.0.100 and, with `PACK_CHECK_SDK=10.0.404`, on 10.0.404, for net9.0 and net10.0; (5) after every run, including failing ones, `~/.nuget/packages/confit` no longer exists; (6) both validators report 18 errors for the integration suite when it opts out with `ConfITCopyTestFiles=false`, 0 when it uses the targets. | Acceptance criteria evidence. | — |
| 2026-11-23 | [Implementation] Gate on the finished tree: 7 stages passed — unit 501 on both frameworks, component 33, applauncher 7, integration 42 + rerun pass, pack. | — | — |

## Open Questions

<!-- When resolved, capture as decision above and remove from here. -->

## Constraints

- No runtime code change: `BaseTest`, `ResultMatcher`/`MatchResult`, `TestHttpClient`, `TestReader` and the 3-column rows stay as they are.
- An explicit `<None Update>` entry always keeps working and keeps its own `CopyToOutputDirectory`.
- The pack check's verdict does not depend on the network, the machine's cached ConfIT versions or the order of runs.

## Key Files

- `src/ConfIT/build/ConfIT.targets`, `src/ConfIT/ConfIT.csproj`
- `test/PackCheck/Consumer/`
- `tools/pack-check.sh`, `tools/check-package.sh`, `tools/check-testcases.py`, `tools/verify-suite.sh`, `Makefile`
- `example/User.IntegrationTests/User.IntegrationTests.csproj`
- Docs: `doc/suite-setup.md`, `example/README.md`, `skills/*/SKILL.md`, the troubleshooting references, `CLAUDE.md`, `CHANGELOG.md`
