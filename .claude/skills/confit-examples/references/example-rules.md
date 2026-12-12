# How to write an example

Treat an example as production test code: it runs in CI, a red one blocks the build, and other people (and the shipped agent skills) copy it. Build the smallest example that really demonstrates the capability, and prove it.

## Where it goes

The repository's rule (`CLAUDE.md`, "Keeping Examples in Sync"). `.claude/skills/tools/example-coverage.py` applies it to names found in `src/`; for a syntax or behaviour with no name, apply it yourself:

| The capability | Build it in |
|---|---|
| A response, matcher, variable, ordering or lifecycle feature | `User.ComponentTests` **and** `User.IntegrationTests` |
| A mock feature (`mock:`, stubs, `verify`, `strict`, faults, `responses`) | `User.ComponentTests` and `User.ComponentTests.AppLauncher` (the service as a real process). Integration has no mocks by design |
| A command-mode startup key (`command`, `env`, `readiness`) | the AppLauncher `suite.config.yaml` |
| Any other `suite.config.yaml` key | a suite whose mode the key belongs to |
| An extension point in C# (an override of `BaseTest`, a processor) | not a YAML example, and a C# change is outside the boundary: propose it in the report for a maintainer |

Add to an existing file only when the capability belongs with what is already there (a test appended at the end, never an edited expectation). Otherwise start a new file.

## The file

1. **Name and number it.** `NN-topic.yaml`, numbered after the last file in that suite. The topic names the capability (`semantic-matchers`, not `misc`); the same topic in two suites keeps one name even when the numbers differ.
2. **Open with a header comment.** The first comment sentence names the capability and ends with a full stop: `# Semantic matchers — the type, size and choice checks beyond the ones used elsewhere.` The feature map (`python3 .claude/skills/tools/check-docs.py --map`) and the docs read it, so it must be true and short. Say what the tests demonstrate and any rule that isn't obvious.
3. **Block-style YAML**, two spaces. Flow style only for a trivially short mapping. New example files are YAML, never JSON.
4. **Tag every test**: a feature tag, and `rerunnable` when the test creates data, so `make integration`'s second pass runs it again against the same environment.
5. **Make it rerunnable**: generate anything unique (`{{$randomEmail}}`, `vars`) and don't rely on a record from a previous run.
6. **`depends:` is file-scoped.** A test that needs earlier state lives in the same file as its prerequisite.
7. **Register it.** A new file under `User.ComponentTests/TestCase/` or `User.ComponentTests.AppLauncher/TestCase/` needs `<None Update="TestCase\NN-topic.yaml"><CopyToOutputDirectory>Always</CopyToOutputDirectory></None>` in that project's `.csproj`, or it will not exist at runtime. The integration suite imports the package's build targets and copies `TestCase/**` and `Hooks/**` itself.

## What to assert

- **Something only the capability can decide.** A matcher example whose field can't fail the matcher proves nothing. Prefer a claimed field (`semantic:` leaves the exact comparison) with `body: {}` or a subset, so removing the matcher changes the result.
- **Use the existing endpoints first.** The sample service has users, `/api/examples/*`, jobs, text and XML routes and GraphQL. If none returns the shape you need, see `sample-service.md`; don't bend an example around it.
- **Only passing examples.** Negative paths (a failing matcher, an error message) belong to the unit-test pipeline harness, not here.

## Prove it

From the repository root, run what you touched and read the counts: they may only grow.

```bash
make component                 # in-process component suite
make component.applauncher     # the service as a real process, when you touched that suite
make integration               # also runs the rerunnable second pass; needs ports 5170, 9999, 8888, 8887 free
make skills                    # the example validators accept the new files
make examples.check            # the capability is no longer a gap, and nothing else became one
```

Before `make integration` or the AppLauncher suite check the ports: `lsof -nP -iTCP:5170 -iTCP:9999 -iTCP:8888 -iTCP:8887 -sTCP:LISTEN`; `make services-stop` frees them. The full gate (`bash .lattice/scripts/run-verification.sh .lattice/verification.yaml`) is the final proof.

**The red proof.** For each new example, break what it demonstrates and watch it fail, then restore: tighten a bound (`lessThan(100)` to `lessThan(10)`), change a choice, drop a matcher. For a suite-config key, set a value that makes a dependent test fail (an `env` timeout raised past a stub's delay). Report what you broke and what failed. An example you could not make fail is not finished.

If an example can't be made to pass because the capability misbehaves, that is a bug, not a coverage gap: stop, report it with the failing output, and don't weaken the example.

## After it passes

Tell the user which capabilities now have examples and that `confit-docs` can link them (`tmp/handoff/examples-built.md` lists them). Don't edit the docs from here.
