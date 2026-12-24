# The questions every capability must answer

A capability is often documented well on one page and invisible everywhere it matters. Features interact: a cleanup step meets the tag filter, a retry meets `ITestProcessor.After`, a hook meets AppLauncher. Walk each capability in scope through these questions; each "no" is a G5 or G8 gap unless the answer is genuinely "not applicable" (say so in the report, so the next audit doesn't ask again).

For each one, open the named page and read the section. A matching word is not an answer.

## The questions

| # | Question | Look on | What a good answer contains |
|---|---|---|---|
| 1 | **What is it, and why would I use it?** | the owner page (`page-ownership.md`) | the user problem first, then the syntax; defaults stated |
| 2 | **Is there an example I can run?** | the owner section; the example file | a `📄 Live example:` link to a real file under `example/`, and the example really shows the capability. If no example exists, that is a G3 gap: it becomes a request for `confit-examples` |
| 3 | **Where does it run?** | the owner section | component (in-process), AppLauncher (command mode), integration; mock-only features say they are component-only |
| 4 | **What does it look like when it fails?** | `failure-output.md` | the exact message shape, quoted from `src/` or a test, and what to do about it |
| 5 | **How does it meet `depends:`?** | `test-dependency-graph.md` | what happens to dependents when this feature's test fails, is skipped, retried, or is a teardown step |
| 6 | **How does it meet the tag and name filters?** | `test-filtering.md` | whether it runs when the filter excludes its test (teardown steps and suite hooks do) |
| 7 | **How does it meet retry, delays and timeouts?** | `test-file-format.md` (retry section) | what is repeated, what happens once (`Before`, `extract`, mocks, `After`), what is not retried |
| 8 | **How does it meet mocks?** | `mock-interactions.md` | when mock checks run relative to attempts; which mock fields are mock-only |
| 9 | **How does it meet suite setup, hooks and teardown?** | `suite-setup.md`, `test-file-format.md` | per-fixture-instance behaviour, ordering, what a failed step does |
| 10 | **How does it meet AppLauncher (command mode)?** | `app-launcher.md` | anything that differs when the service is a real process, such as hooks and readiness |
| 11 | **Can I extend or override it?** | `extending-confit.md` | overridable members (`Execute`, `Verify`, `SaveApiResponse`, `Log`), interfaces, and what an override must keep doing |
| 12 | **Does it change anything for people who already use ConfIT?** | `upgrading.md`; `CHANGELOG.md` | an entry for every `Compatibility`, `Behaviour change` or `Breaking` note: what changed, who is affected, what to do |
| 13 | **Can a reader reach it from the front door?** | `README.md`, `doc/Package.Readme.md`, `website/sidebars.js` | the page's row lists it; a headline capability appears in the NuGet readme and, if it changes the pitch, a request to `confit-website` for a homepage card |
| 14 | **Is it in the agent skills' view of the world?** | `skills/*/references/*.md` | the skills say "no retry" or "no teardown" only if that is still true (report stale limitation lines; they are not edited here) |

## How to use it

- Don't ask all 14 about every key. A new matcher answers 1, 2, 4 and 13; a new lifecycle feature (hooks, retry) answers nearly all. Ask the questions the capability could plausibly touch, and write "n/a" with a reason for the rest.
- Questions 5 to 10 are where gaps hide, because they need a second page to change. Check them first for any feature that adds behaviour (as opposed to a new vocabulary word).
- Question 4 needs the real text. Search `src/` and `test/` for a fragment of the message (`grep -rn "Failed after" src test`), quote it, and note which test pins it.
- Question 12 starts from the changelog: read the unreleased section, not memory of what changed.

## Examples of gaps these questions find

- A feature documented on its owner page but missing from the failure page (4): the retry exhaustion message, the mock count message.
- A lifecycle feature missing from the filtering page (6): a reader who sets `TEST_TAGS` in CI will wonder whether teardown still runs.
- A protected virtual member never described as overridable (11): a consumer can't learn that `Verify` may be overridden, or that the library no longer references an assertion framework.
- A behaviour change visible only in the changelog (12): the page for upgraders doesn't exist.
