# Building a missing example

A capability with no example is a gap in two places. The docs can't show a live example, and CI never runs the capability end to end, so a regression in it goes unnoticed. The example suites are both the documentation's ground truth and the project's regression gate, so this skill builds the missing example instead of writing around it.

You may only add to the component, integration and AppLauncher example projects (`TestCase/`, `Hooks/`, `suite.config.yaml`, and the `<None Update>` registration line). Anything else, in particular the sample service, the C# test classes and the library, is outside the write boundary (`SKILL.md`).

Treat the examples as production test code: they run in CI, a red example blocks the build, and other people (and the agent skills) copy them. Build the smallest one that really demonstrates the capability, and prove it.

## When to build one

- The audit found a surface item the example suites never use (script `examples` warnings, kind **G3**), or a capability whose only coverage is a unit test.
- The user asked you to document something the examples don't show.
- A page needs a live example and the closest file shows something else.

Approving the gap report approves building the example it proposes. If you are unsure which capability an example should demonstrate, say what you'd build in the report and ask.

## Where, and in how many suites

The repository's rule (`CLAUDE.md`, "Keeping Examples in Sync"): a DSL feature gets examples in **both** `example/User.ComponentTests/TestCase/` and `example/User.IntegrationTests/TestCase/`. Then:

| The capability | Build it in |
|---|---|
| A response, matcher, variable, ordering or lifecycle feature | component **and** integration |
| A mock feature (`mock:`, stubs, `verify`, faults) | component, and `User.ComponentTests.AppLauncher` (the service as a real process). Integration has no mocks by design |
| A `suite.config.yaml` key | the suite's `suite.config.yaml`, in the suite whose mode the key belongs to |
| A command-mode feature | `User.ComponentTests.AppLauncher` |
| An extension point in C# (an override of `BaseTest`, a processor) | not a YAML example, and a C# change is outside the write boundary: propose it in the report with the exact class change for a maintainer |
| A capability the sample service can't show (no endpoint returns a URL, a boolean, a null or a timestamp for a matcher to check) | outside the write boundary: report **blocked** with the endpoint you'd add (route, response body); build the part of the example the existing endpoints allow |

## How to build it

1. **Name and number it.** The file name is `NN-topic.yaml`, numbered after the last file in that suite; the topic names the capability (`semantic-matchers`, not `misc`). The same topic in both suites keeps the same name even when the numbers differ.
2. **Open with the header comment.** The first comment sentence names the capability and ends with a full stop: `# Semantic matchers — the type, emptiness, size and choice checks beyond the ones used elsewhere.` The feature map (`python3 tools/check-docs.py --map`) and the docs read it, so it has to be true and short. Say what the tests demonstrate and any non-obvious rule.
3. **Write block-style YAML.** New example files are YAML, two spaces, no flow-style mappings except trivially short ones (`CLAUDE.md`). Each test has `tags` (a feature tag, and `rerunnable` when the test creates data, so `make integration`'s second pass covers it).
4. **Make it rerunnable.** Integration data persists between the two passes of `make integration`: generate anything unique (`{{$randomEmail}}`, `vars`), and don't rely on a record existing from a previous run.
5. **Use the existing endpoints, and only them.** The example service has users, `/api/examples/*`, jobs, text and XML endpoints, GraphQL. This skill does not edit the service (`example/User.Api`, `example/JustAnotherService`): if the capability needs a response shape none of them has, report it as **blocked** with the proposed route and body, build what the existing endpoints allow, and leave the rest for a maintainer. Never bend an example (a pattern that always matches, a matcher on the wrong field) to make it pass.
6. **Assert something the feature decides.** An example that passes without the feature proves nothing. Where it is cheap, show it red: remove or break the thing under demonstration, watch the example fail, restore it.
7. **Only passing examples.** Example suites must pass. Negative paths (a failing matcher, an error message) are proven in the unit-test pipeline harness, not here.
8. **Register the file.** A new file under `User.ComponentTests/TestCase/` or `User.ComponentTests.AppLauncher/TestCase/` needs a `<None Update="TestCase\NN-topic.yaml"><CopyToOutputDirectory>Always</CopyToOutputDirectory></None>` entry in that suite's `.csproj`, or it will not exist at runtime. The integration suite imports the package's build targets and copies `TestCase/**` and `Hooks/**` by itself.
9. **Tests that depend on earlier state live in the same file** as their prerequisite (`depends:` is file-scoped).

## Prove it

Run the targets that cover what you touched, from the repository root, and read the counts: they may only grow.

```bash
make component                 # in-process component suite
make component.applauncher     # the service as a real process, if you touched that suite
make integration               # also runs the rerunnable second pass; needs ports 5170, 9999, 8888, 8887 free
make skills                    # the example validators accept the new files
python3 tools/check-docs.py --only examples   # the capability is no longer reported as undemonstrated
```

Before `make integration` or the AppLauncher suite, check the ports: `lsof -nP -iTCP:5170 -iTCP:9999 -iTCP:8888 -iTCP:8887 -sTCP:LISTEN`; `make services-stop` frees them. The full gate (`bash .lattice/scripts/run-verification.sh .lattice/verification.yaml`) runs everything in order and is the final proof before reporting.

If an example can't be made to pass because the capability itself misbehaves, that is a bug, not a docs gap: stop, report it with the failing output, and don't weaken the example.

## Then document it

Once the example passes, link it from the owning section as a `📄 Live example:` (`writing-standards.md`) and add its topic to the capabilities table in `page-ownership.md`. Re-run `python3 tools/check-docs.py`: the orphan and undemonstrated warnings for that capability should be gone.

## Report it

In the update report list each example built: files (both suites), the tests added, the make targets run and their counts, and every example you could not build inside the write boundary with the maintainer change it needs.
