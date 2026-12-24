# Make a suite safe to run twice

**You need this when** an integration suite runs against QA or staging, which keep their data. The second run then collides with the first: a user that already exists, a unique email that is taken, a record a failed run left behind.

A suite is safe to run twice when three things hold: the data it creates is **unique per run**, the data it creates is **removed afterwards**, and anything it needs to *already exist* is **put there by the suite**, not assumed. ConfIT has a declarative tool for each, and a way to check the result.

## Step 1: generate the data that must be unique

Anything the service enforces as unique (an email, a username, a reference number) must differ on every run. Declare it once per test with `vars` and a generator, and use it wherever the test needs it:

```yaml
CreateUser_GeneratedEmail:
  tags: [generated-data, rerunnable, user]
  vars:
    email: "{{$randomEmail}}"            # a new address at example.com each run
  api:
    request:
      method: POST
      path: /api/user
      body:
        name: generated
        email: "{{email}}"
        age: 30
    response:
      statusCode: 201
      body: {}
      matcher:
        semantic:
          id: greaterThan(0)

GetUser_ByGeneratedEmail:
  depends: [CreateUser_GeneratedEmail]
  api:
    request:
      method: GET
      path: "/api/user/{{CreateUser_GeneratedEmail.email}}"   # another test reads it by name
```

`vars` are evaluated once per test, so the value is the same wherever the test uses `{{email}}`, and another test in the file reaches it as `{{CreateUser_GeneratedEmail.email}}`. The generators are `{{$uuid}}`, `{{$randomEmail}}`, `{{$randomString(n)}}`, `{{$randomInt(a,b)}}`, `{{$now}}`, `{{$timestamp}}` and `{{$runId}}`; see [Generated values](./variable-extraction-and-injection.md#generated-values).

Tag every test that creates data `rerunnable`: it is how Step 4 finds them.

📄 Live example: [`User.IntegrationTests/TestCase/11-generated-data.yaml`](../example/User.IntegrationTests/TestCase/11-generated-data.yaml)

## Step 2: remove what the run created

Unique data stops collisions but still fills the environment. Add a `teardown:` block to the file; its steps run after the file's tests whenever at least one of them ran, **even when a test failed**, and whatever the tag filter says:

```yaml
CreateUser_ForTeardown:
  tags: [teardown, rerunnable, user]
  vars:
    email: "{{$randomEmail}}"
  api:
    request:
      method: POST
      path: /api/user
      body:
        name: teardown-user
        email: "{{email}}"
        age: 52
    response:
      statusCode: 201
      body: {}
      extract:
        teardownUserId: $.body.id
      matcher:
        semantic:
          id: greaterThan(0)

teardown:
  DeleteUser_Cleanup:
    depends: [CreateUser_ForTeardown]
    api:
      request:
        method: DELETE
        path: "/api/user/{{teardownUserId}}"
      response:
        statusCode: 204

  GetUser_AfterCleanup:                  # read it back: a 204 only proves the status
    depends: [DeleteUser_Cleanup]
    api:
      request:
        method: GET
        path: "/api/user/{{teardownUserId}}"
      response:
        statusCode: 404
        body:
          error:
            status: 404
            code: NotFound
            description: "User doesn't exist with Id : {{teardownUserId}}"
```

A step whose variable was never extracted (the create failed before returning an id) is **skipped, not failed**: there is nothing to clean up. A step that fails is its own failed row, and the steps after it still run.

📄 Live example: [`User.IntegrationTests/TestCase/16-teardown-and-hooks.yaml`](../example/User.IntegrationTests/TestCase/16-teardown-and-hooks.yaml). See [`teardown`](./test-file-format.md#teardown).

## Step 3: put in place what the whole suite needs

Some tests read a record they did not create: a known user, a reference row. Create it in a **setup hook** and remove it in a **teardown hook**, so the suite does not depend on what an environment happens to contain. Hooks are files of steps, written like tests, named in `suite.config.yaml`:

```yaml
integration:
  local:
    api:
      url: http://localhost:5170
    hooks:
      setup: Hooks/setup.yaml        # before the first test
      teardown: Hooks/teardown.yaml  # when the suite is disposed, before the summary
```

```yaml
# Hooks/setup.yaml
CreateSuiteUser:
  vars:
    email: "{{$randomEmail}}"
  api:
    request:
      method: POST
      path: /api/user
      body:
        name: suite-user
        email: "{{email}}"
        age: 41
    response:
      statusCode: 201
      body: {}
      extract:
        suiteUserId: $.body.id         # tests, and the teardown hook, use {{suiteUserId}}
      matcher:
        semantic:
          id: greaterThan(0)             # `extract` does not take the field out of the comparison
```

- **A failed setup step stops the suite from starting** and names the step; a failed teardown step is reported and the rest still run.
- **Hooks run once per fixture instance**, so a suite with two test classes, each with its own fixture, runs them twice. Generated values, as above, keep the second run from clashing with the first inside the service, but a step that declares `vars` or `extract` can run only once per process, because variable names are process-wide: the second fixture fails its startup with a variable collision that names the step. When a hook step extracts a value, share one fixture between the classes (an xUnit collection fixture).
- **List the `Hooks` folder in `ConfITTestFolders`** (`<ConfITTestFolders>TestCase;Hooks</ConfITTestFolders>`) so the files are copied to the output folder.

📄 Live example: [`User.IntegrationTests/Hooks/`](../example/User.IntegrationTests/Hooks) and [`suite.config.yaml`](../example/User.IntegrationTests/suite.config.yaml). See [Suite hooks](./suite-setup.md#suite-hooks).

## Step 4: prove it

"I think it is safe" is not evidence. Run the suite, then run the tagged tests again against the **same** environment, without resetting it:

```bash
dotnet test                                   # the whole suite
TEST_TAGS=rerunnable dotnet test --no-build   # the second pass, same environment
```

That is exactly what the example project's `make integration` does: it runs the suite, then the `rerunnable` tests once more against the same running services, without wiping the database. If the second pass fails, the first failing test names the collision: a fixed value somewhere that should be generated.

## What can go wrong

| Symptom | Cause | Fix |
|---|---|---|
| The second run fails with "already exists" or a duplicate-key error | a fixed email, name or reference in a test | generate it with `vars` and a generator |
| The environment fills up over many runs | a test creates data and nothing removes it | add `teardown:` steps, or a bulk cleanup call scoped to `{{$runId}}` |
| A cleanup step is skipped | its variable was never extracted, because the creating test failed first | expected: nothing was created, so nothing is removed |
| Cleanup did not run at all | the test process was killed outright | unique data limits the damage; ConfIT cannot run a step in a process that is gone |
| A test reads a record that is not there | it relied on data another run created | create it in a setup hook |
| Setup runs twice | two test classes, each with its own fixture | share one fixture between the classes; two fixtures work only for hook steps that are generated and have no `vars` or `extract` |

Set `CONFIT_RUN_ID` (for example to your CI run number) to give `{{$runId}}` a value you can search for in the environment afterwards. See [Generated values](./variable-extraction-and-injection.md#generated-values).
