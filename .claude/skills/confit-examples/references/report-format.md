# The coverage report, and example requests

## The report (`tmp/examples-audit/coverage-report.md`)

Keep it scannable: the numbers first, then one entry per capability or group, then what is blocked and what needs approval.

```markdown
# Example coverage report

Date, branch and commit; scope; the line `make examples.check` printed ("N capabilities: ..."); what was and was not run.

## Summary
| | Count |
|---|---|
| Gaps, buildable with existing endpoints | n |
| Gaps that need an approved sample-service route | n |
| Pending: can now be built | n of m |
| Pending: still blocked (a service, fixture or library change) | n of m |
| Waived whose reason no longer holds | n |
| Promises with no manifest entry (proposed) | n |
| Health findings (a twin drifted, an example that would pass without its feature) | n |

## Proposed examples
### E-1 `<capability>` has no example in <suite>
- **Missing from**: the suites the tool names; where it is shown today
- **Propose**: file in each suite, the tests, the endpoint (existing, or a route below), and the manifest change (the marker that replaces `pending`, or the new entry)
- **Asserts / red proof**: what only the feature can make pass, and how it will be broken to prove it
- **Approval**: yes or no (a route needs it)

## Routes that need approval
### R-1: GET api/examples/N   (additive, fixed data)
Returns the exact body; the capabilities it unblocks; the examples that use it; why no existing route will do.

## Blocked
- the capability, why (a service, fixture or library change), and the change a maintainer would make

## Proposed manifest entries
- id, kind, `means`, `where`, `marker`: for a promise that has no name in `src/` and no entry (the file's header lists the fields)

## Health findings
- an example that would pass without its feature; twin files with tests only one has; a marker that is too loose

## Not checked
- anything not run
```

## An example request from `confit-docs` or `confit-feature`

When another skill finds a capability with no example, it does not build one: it writes the request to `tmp/handoff/example-requests.md` and tells the user. Read it in phase 1, treat each entry as a gap to judge, and answer in the report.

```markdown
## Request: <capability>
- **Surface items**: `isUrl`, `isBoolean`   (names as the coverage tool prints them)
- **Page that will link it**: doc/matchers-and-patterns.md, section "semantic"
- **Wanted**: a passing example in the component and integration suites
- **Why**: docs gap D-016 in tmp/docs-audit/gap-report.md
```

After building, write `tmp/handoff/examples-built.md` so the docs skill can link them:

```markdown
## Built: <capability>
- **Files**: example/User.ComponentTests/TestCase/17-semantic-matchers.yaml, example/User.IntegrationTests/TestCase/18-semantic-matchers.yaml
- **Tests**: GetExample_NotNullNotEmptyAndABound, CreateJob_StatusIsOneOfTheKnownStates
- **Shows**: isNotNull, isNotEmpty, lessThan, oneOf
```
