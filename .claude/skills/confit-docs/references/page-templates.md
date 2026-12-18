# Page and section templates

Use the template for the kind of text you are writing. Each is a skeleton; the content must come from the code and the example, not from the template.

## 1. A reference section (an H2 on an owner page)

Order: the problem, the syntax, the rules, the failure, the example. A reader scanning for syntax finds it second; a reader asking "why would I" gets it first.

````markdown
## Retry, delays and timeouts

For work that settles after the call returns (an asynchronous job, a lagging replica), the test's own
expectation is the poll condition:

```yaml
PollJob_UntilDone:
  api:
    retry:
      attempts: 5          # total sends, the first included; 1 means no retry
      intervalMs: 100
    request:
      method: GET
      path: "/api/jobs/{{jobId}}"
    response:
      statusCode: 200
      body:
        status: done
```

- **What is retried:** ... (one bullet per rule; defaults and limits stated)
- **What happens once:** ...
- **When it runs out:** the failure reads `Failed after 3 attempts. The last attempt: ...` (see
  [Reading failure output](./failure-output.md#...)).
- **One difference from a test without retry:** ... (a behaviour a reader would not guess)

📄 Live example: [`User.IntegrationTests/TestCase/17-retry-and-timeout.yaml`](../example/User.IntegrationTests/TestCase/17-retry-and-timeout.yaml)
````

Rules: state every default; state the failure; put the surprising behaviour in its own bullet; end with the live example.

## 2. A guide (a whole page that answers a task)

Aim for 120 to 250 lines. A guide does not repeat the reference; it sequences it and links to it.

````markdown
# Make a suite safe to run twice

**You need this when** an integration suite runs against QA or staging, which keeps its data, and the
second run collides with the first (a duplicate email, a user that already exists).

## The idea
Two or three sentences: what makes a run repeatable (unique data, cleanup, a known starting record).

## Step 1: generate the data that must be unique
Short explanation, snippet, link to [Generated values](./variable-extraction-and-injection.md#generated-values).

## Step 2: clean up what the run created
...

## Step 3: prove it
The check that turns "I think it is safe" into evidence (run the tagged tests twice; what a failure on the second run means).

## What can go wrong
| Symptom | Cause | Fix |
|---|---|---|

## Where to read more
Links to the reference sections the guide leaned on.

📄 Live example: [`...`](../example/...)
````

Rules: one task per guide; every step has a snippet taken from an example file; the last step is a way to check; links go to the owner pages, not copies of them.

## 3. An upgrade entry (`doc/upgrading.md`)

The page opens with who it is for and how to use it: scan the headings, find the ones that apply to you. Group entries under the release they ship in (the unreleased changes sit under a heading the maintainer renames to the version at release time). One entry per CHANGELOG `Compatibility`, `Behaviour change` or `Breaking` note, in this shape:

```markdown
### A stub's own `Content-Type` header is now honoured

**Affects** component suites whose mock responses set a `Content-Type` in `headers`.

**What changed.** The JSON content type was applied after a stub's headers, so a custom `Content-Type`
was overwritten. It is now the default only when neither `contentType` nor `headers` sets one.

**What to do.** Nothing, unless a test relied on the overwrite: such a stub is now served with the type
it declares. To keep JSON, remove the header.

See [Text and XML stubs](./mock-interactions.md#text-and-xml-stubs).
```

Rules: the heading says what changed, in plain words, not the feature name; **Affects** says who, so a reader who isn't affected stops reading; **What to do** is concrete, and says "nothing" when that is true; quote identifiers in backticks exactly as the CHANGELOG does (the script matches entries by them).

## 4. A troubleshooting entry

```markdown
### `Address already in use` when the suite starts

**Symptom.** `System.Net.HttpListenerException : Address already in use`, or a component test that cannot bind port 8888.

**Cause.** A previous run left the mock server or the service running, or two test hosts picked the same port.

**Fix.** `make services-stop`, or find the owner with `lsof -nP -iTCP:8888 -sTCP:LISTEN`. Ports are set in `suite.config.yaml` (`mock.url`, `api.url`).

See [AppLauncher](./app-launcher.md#stopping-the-process).
```

Rules: the symptom is the exact text a person would search for; one cause per entry (split otherwise); the fix is a command or a setting, not advice.

## 5. A failure-message entry (`doc/failure-output.md`)

One entry per distinct failure kind, in the order a run produces them (status, headers, assertions, body, mocks). Quote the message from `src/` or a test; say which.

````markdown
### The attempts ran out

```
Failed after 3 attempts. The last attempt:

Response body mismatch: ...
```

**What it means.** The test retried (`api.retry`) and its own verification never passed; what follows is the **last** attempt's failures.
**What to do.** Check whether the service reaches the expected state at all (one manual call), then raise `attempts` or `intervalMs`.
````

Rules: verbatim message (grep it first); say what the reader should do next; link to the section that owns the feature.
