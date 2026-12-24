# When an example needs the sample service to change

The example service (`example/User.Api`) exists to give the examples something to call. Sometimes a capability can't be shown because no route returns the shape it checks: a URL, a boolean, a null, an empty string, a timestamp. This skill may add a **route** in that case, if the user approves it. It may not change anything that already exists.

## When a route is justified

- The capability is a real library feature and an example is missing (a gap from the coverage tool).
- Every existing endpoint was checked: a different existing route can't show it, even with a subset body or a matcher.
- The new route is small: a controller method that returns a fixed object.

**Prove "no endpoint returns it" before saying so.** List the routes (`grep -n "Http\|Route" example/User.Api/Controller/*.cs`), then read each controller and the models behind it, including the echo routes: `GET /api/auth/verify` returns whatever `Authorization` header it received, an empty string when there is none, which is enough for `isEmpty` in a suite with no auth. Search the response models for the type you need (`bool`, `DateTime`, `Uri`, an empty collection). A claim that rests on a guess has already been wrong once in this repository.

If the capability needs more than that (a new handler, a database change, a different model), or a library change, it is **blocked**: report it for a maintainer.

## The rules for a route

1. **Additive only.** A new method on an existing controller in `example/User.Api/Controller/`, or a new controller file there. Never change an existing route, its response, a handler, a model, a setting or a filter. `git diff` on `example/User.Api/` shows only added lines, and the report says so.
2. **Fixed, deterministic data.** No clock, no randomness, no global counters. The example asserts the response exactly, on every machine, on the second pass of `make integration`. A counter keyed to a resource id (like the jobs route) is fine; one shared by all callers is not.
3. **Inline, like its neighbours.** Return an anonymous object from the controller the way `SomeMoreExamplesController` does, with lower-case property names, so the JSON is what the example expects.
4. **A comment that says what the route is for.** One line naming the shapes it returns and the examples that use it.
5. **Reachable in every suite that needs it**: in-process (component), and as a real process (AppLauncher and integration). A plain controller route is.

## Getting approval

Approval is per route. In the coverage report, for each route give the verb and path, the exact response body, the capabilities it unblocks and the examples that will use it. The user approves in the conversation; only then add the route. The report shows `git status` and `git diff --stat`, with nothing changed outside the route.

```markdown
### Route R-1 (needs approval): GET api/examples/5
Returns:  { "id": 5, "homepage": "https://example.com/users/5", "active": true, "deletedAt": null,
            "nickname": "", "roles": ["admin"], "tags": [], "score": 42, "status": "done",
            "createdAt": "2026-01-15T10:30:00Z" }
Unblocks: isUrl (homepage), isBoolean (active), isEmpty (nickname, tags), isIsoDateTime (createdAt), isNull (deletedAt)
Used by:  NN-semantic-matchers.yaml in the component and integration suites
```

## Prove it did no harm

After adding a route, run the suites **before** writing the example that uses it: every existing example must still pass with the same counts. Then write the example against it. A route that changes the count of existing tests, or any of their results, is wrong and goes.
