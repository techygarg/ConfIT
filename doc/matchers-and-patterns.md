# Matchers and Patterns

API responses often contain fields that are dynamic — generated IDs, timestamps, server-assigned values — that can't be matched with an exact expected value. ConfIT's matcher system lets you express the right assertion for each field without writing C# code.

All matchers are declared inside the `matcher` key of the `response` section.

```json
"response": {
  "statusCode": 200,
  "body": { ... },
  "matcher": {
    "ignore":   [...],
    "pattern":  { ... },
    "semantic": { ... }
  }
}
```

The three matcher types are independent and can be combined in the same test. They are applied in this order:
1. `semantic` — validate and remove named-matcher fields
2. `pattern` — validate and remove regex-matched fields
3. `ignore` — remove excluded fields
4. `assert` — body values the assertions select are removed too (see [Assertions](#assertions-assert))
5. `mode` / `arrayOrder` — relax the comparison (optional, see [Relaxed matching](#relaxed-matching-mode-and-arrayorder))
6. Structural diff on whatever remains

---

## `ignore`

Removes the listed fields from both the actual and expected response before the structural diff. Use when a field is dynamic and you have no assertion to make about it. `ignore` does not check that the field is there: a field the response lacks passes too. To require it, claim it with `semantic: isNotNull` or an `assert` with `exists`. A bare name matches the field at every depth — see [Nested field paths](#nested-field-paths).

**Syntax:** array of field paths.

```json
"matcher": {
  "ignore": ["id", "createdAt"]
}
```

**Example — ignore a server-generated ID:**

```json
"response": {
  "statusCode": 200,
  "body": {
    "name": "test",
    "email": "test@test.com",
    "age": 10
  },
  "matcher": {
    "ignore": ["id"]
  }
}
```

The `id` field is present in the actual response but excluded from comparison. The remaining fields are diffed exactly.

📄 Live example: [`User.IntegrationTests/TestCase/03-response-matchers.yaml` — `GetUser_IgnoreMatcher`](../example/User.IntegrationTests/TestCase/03-response-matchers.yaml)

---

## `pattern`

Validates a field's value against a regular expression, then takes the field out of the response before the structural diff. Use when you know the format or range of a value but not its exact content.

**Syntax:** object mapping field path → regex string.

```json
"matcher": {
  "pattern": {
    "id": "^[0-9a-f-]{36}$"
  }
}
```

**Leave the field out of the expected body.** `pattern` removes it from the response only, so a value you also write in `response.body` is reported as missing. (`semantic`, `ignore` and `assert` remove a field from both sides.) A value that does not match the regex is reported on its own line, with the field, the pattern and the value. Like `ignore`, a `pattern` path that matches no field passes: the pattern does not check that the field is there (`semantic` does fail on an absent field).

**Example — assert ID is within a numeric range:**

```json
"response": {
  "statusCode": 201,
  "body": {},
  "matcher": {
    "pattern": {
      "id": "^(0|[1-9][0-9]?|100)$"
    }
  }
}
```

📄 Live example: [`User.IntegrationTests/TestCase/03-response-matchers.yaml` — `GetUser_PatternMatcher`](../example/User.IntegrationTests/TestCase/03-response-matchers.yaml)

**Example — multiple pattern fields:**

```json
"matcher": {
  "pattern": {
    "id":  "^(0|[1-9][0-9]?|100)$",
    "age": "^(0|[1-9][0-9]?|100)$"
  }
}
```

📄 Live example: [`User.IntegrationTests/TestCase/03-response-matchers.yaml` — `GetUser_PatternMatcher`](../example/User.IntegrationTests/TestCase/03-response-matchers.yaml)

---

## `semantic`

Named, type-aware matchers. Instead of writing regex, declare what a field *is* using a built-in matcher name. Validated fields are removed from both sides before the structural diff.

**Semantic matchers are the enhanced version of `pattern`.** The same mechanic — validate then remove — but without the regex. Where `pattern` requires `^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-...$`, semantic lets you write `"isUuid"`. The intent is immediately readable, there's nothing to get wrong, and failure messages name the field and matcher rather than showing a diff.

**Decision guide — which matcher to use:**
- **Use `semantic`** when a built-in covers your case. Prefer it over `pattern` for any standard format, type, or range check.
- **Use `pattern`** when you need a specific regex that no built-in expresses — a custom format, a constrained string shape, a legacy code pattern.
- **Register a custom matcher** (via `SuiteConfig.CustomMatchers`) when the same domain-specific assertion repeats across multiple tests and deserves a name of its own.
- **Use `ignore`** only when you have no assertion to make about the field at all — not its format, not its type, not its range.

**Syntax:** object mapping field path → matcher spec (name or `name(param)`).

```json
"matcher": {
  "semantic": {
    "id":        "isUuid",
    "createdAt": "isIsoDateTime",
    "count":     "greaterThan(0)",
    "name":      "hasLength(1,100)"
  }
}
```

If a field listed under `semantic` is absent from the actual response, the test fails explicitly — it does not silently pass.

### Format matchers

| Matcher | Validates |
|---|---|
| `isUuid` | RFC 4122 UUID — `xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx` (case-insensitive) |
| `isIsoDate` | Date only — `yyyy-MM-dd`, or a date-time at midnight as a .NET date-only value is written (`2026-05-31T00:00:00`) |
| `isIsoDateTime` | ISO 8601 / RFC 3339 datetime: `yyyy-MM-ddTHH:mm`, optional seconds and fraction, optional `Z` or an offset (`+05:30`, `+0530`, `+05`); `t` and `z` may be lower case. Other date texts (`Sun, 31 May 2026 10:00:00 GMT`, a space instead of `T`) fail |
| `isEmail` | Email address format — `local@domain.tld` |

```json
"matcher": {
  "semantic": {
    "id":        "isUuid",
    "dob":       "isIsoDate",
    "createdAt": "isIsoDateTime",
    "email":     "isEmail"
  }
}
```

### Type matchers

| Matcher | Validates |
|---|---|
| `isNull` | Field value is JSON `null` |
| `isNotNull` | Field value is not `null` |

```json
"matcher": {
  "semantic": {
    "deletedAt": "isNull",
    "id":        "isNotNull"
  }
}
```

### Emptiness matchers

| Matcher | Validates |
|---|---|
| `isEmpty` | String is `""`, array has 0 elements, or object has 0 properties |
| `isNotEmpty` | Inverse of `isEmpty` |

```json
"matcher": {
  "semantic": {
    "errors": "isEmpty",
    "items":  "isNotEmpty"
  }
}
```

> `isEmpty` / `isNotEmpty` do not accept `null` — use `isNull` for null checks.

### Numeric matchers

| Matcher | Validates |
|---|---|
| `greaterThan(n)` | Numeric field is strictly greater than `n` |
| `lessThan(n)` | Numeric field is strictly less than `n` |

The field must be a JSON number. Applying a numeric matcher to a string fails with a type-mismatch message.

```json
"matcher": {
  "semantic": {
    "id":    "greaterThan(0)",
    "age":   "lessThan(150)",
    "score": "greaterThan(0.5)"
  }
}
```

### Text and choice matchers

| Matcher | Validates |
|---|---|
| `contains(x)` | A text contains `x`, or an array has `x` as an element |
| `startsWith(x)` | A text starts with `x` (case-sensitive) |
| `oneOf(a,b,c)` | The value's text is one of the listed values |
| `isUrl` | An absolute `http` or `https` URL |
| `isBoolean` | A JSON boolean (the text `"true"` fails) |

These behave like the matching [`assert`](#assertions-assert) operators. A parameter may hold a `{{variable}}`: `contains({{userName}})` checks for the value the variable holds. A number's text is the same on every machine (`oneOf(1.5)` matches `1.5` under any culture), and a date is the text the service sent, so `startsWith(2026-01)` works on an ISO timestamp. A custom matcher registered under one of these names is rejected with the "conflicts with a built-in matcher name" error. One difference: the parameter of a semantic matcher is text, so `contains(5)` finds an array element `5` and an element `"5"`, while the `assert` operator `contains: 5` compares the type as well.

### Size matchers

| Matcher | Validates |
|---|---|
| `hasLength(n)` | String length, array element count, or object property count equals `n` |
| `hasLength(min,max)` | Length is within `[min, max]` — both bounds inclusive |

```json
"matcher": {
  "semantic": {
    "zip":   "hasLength(5)",
    "name":  "hasLength(1,100)",
    "tags":  "hasLength(3)"
  }
}
```

**Example — combining format, numeric, and size matchers in one test:**

```json
"response": {
  "statusCode": 200,
  "body": {
    "name": "test"
  },
  "matcher": {
    "semantic": {
      "id":    "greaterThan(0)",
      "email": "isEmail",
      "age":   "greaterThan(0)",
      "name":  "hasLength(1,100)"
    }
  }
}
```

📄 Live example (integration): [`User.IntegrationTests/TestCase/03-response-matchers.yaml` — `GetUser_SemanticMatcher`](../example/User.IntegrationTests/TestCase/03-response-matchers.yaml)  
📄 Live example (component): [`User.ComponentTests/TestCase/03-response-matchers.yaml` — `GetUser_SemanticMatcher`](../example/User.ComponentTests/TestCase/03-response-matchers.yaml)

---

📄 Live example: [`User.ComponentTests/TestCase/17-semantic-matchers.yaml`](../example/User.ComponentTests/TestCase/17-semantic-matchers.yaml) (`isNotNull`, `isNotEmpty`, `lessThan`, `oneOf` on a nested document and a created job; `isUrl`, `isBoolean`, `isNull`, `isEmpty` and `isIsoDateTime`, one field each, in `GetExample5_UrlBooleanNullEmptyAndTimestamp`; the same file runs against real services as [`User.IntegrationTests/TestCase/18-semantic-matchers.yaml`](../example/User.IntegrationTests/TestCase/18-semantic-matchers.yaml))

## Nested field paths

All three matcher types support targeting fields at any depth using `__` as the path separator.

```
parent__child__field  →  parent.child.field
```

**How far a path reaches.** `ignore` and `pattern` find a field by its name and the path above it; `semantic` always addresses the exact path.

- **A bare name** (`id`) matches **every** field called `id` in `ignore` and `pattern`: top-level, nested and inside array elements. In `semantic` it is the top-level field only.
- **An array element is addressed by index in `semantic` only** (`items[0]__id` is `items[0].id`); `ignore` and `pattern` use the `*` segment instead.
- **A `__` path** (`data__id`) matches only the field at that path. An `id` under `metadata` or at the top level is still compared.
- **In `ignore` and `pattern`, a path does not step into an array by itself.** `items__id` does not reach the `id` of each element of `items`; write `items__*__id` ([Array-wildcard segments](#array-wildcard-segments)).

```yaml
matcher:
  ignore:
    - id              # every field called id, at any depth
    - data__version   # only data.version
    - items__*__etag  # etag in each element of items
```

To keep a same-named field elsewhere in the body compared, give the ignored one a path.

📄 Live example: [`User.ComponentTests/TestCase/20-nested-structures.yaml`](../example/User.ComponentTests/TestCase/20-nested-structures.yaml) (`IgnoreBareName_ReachesTheFieldUnderEveryObject`, `PatternBareName_ChecksTheFieldUnderEveryObject`, `IgnoreBareName_ReachesTheFieldInEveryArrayElement`; the same tests run against a real service in [`06-nested-structures.yaml`](../example/User.IntegrationTests/TestCase/06-nested-structures.yaml))

**Example — `ignore` a deeply nested field:**

```json
"matcher": {
  "ignore": ["child3__child4__pincode", "child5"]
}
```

📄 Live example: [`User.IntegrationTests/TestCase/06-nested-structures.yaml` — `GetNestedObject_IgnoreNestedFields`](../example/User.IntegrationTests/TestCase/06-nested-structures.yaml)

**Example — `pattern` on a nested field:**

```json
"matcher": {
  "pattern": {
    "child3__child4__pincode": "^[0-9]{1,6}$"
  }
}
```

📄 Live example: [`User.IntegrationTests/TestCase/06-nested-structures.yaml` — `GetNestedObject_PatternOnNestedField`](../example/User.IntegrationTests/TestCase/06-nested-structures.yaml)

**Example — `semantic` on a nested field:**

```json
"matcher": {
  "semantic": {
    "user__profile__id": "isUuid"
  }
}
```

A `semantic` path that finds no field in the actual response fails the test. An `ignore` or `pattern` path that finds no field passes without checking anything, so check the spelling; to require the field, claim it with `semantic: isNotNull` or an `assert` with `exists`.

---

## Array-wildcard segments

`ignore` and `pattern` accept a literal `*` as a `__`-separated segment to target a field across **every element** of an array, regardless of how many elements the actual response contains — useful for fields that appear on a variable-length array, like a GraphQL `errors` list.

```
errors__*__extensions  →  errors[0].extensions, errors[1].extensions, ...
```

**Example — ignore a field on every entry of an array:**

```json
"matcher": {
  "ignore": ["errors__*__extensions", "errors__*__path"]
}
```

With this, each expected `errors` entry only needs to list the fields being asserted (e.g. `message`), without an index per entry. The array keeps its length, so write one expected entry for every element the response has (`{}` for an element with nothing left to compare).

📄 Live example: [`User.ComponentTests/TestCase/05-graphql.yaml` — `GetUserById_MultipleErrors`](../example/User.ComponentTests/TestCase/05-graphql.yaml)

`*` can also appear mid-path for arrays nested more than one level deep (e.g. `groups__*__members__*__id`). It is not supported as the trailing/leaf segment — `*` selects a parent array to reach into, not the field being matched itself.

---

## Combining matcher types

All three types can be used together in the same test. Each type handles a different set of fields — they do not interfere.

```json
"matcher": {
  "ignore":   ["createdAt"],
  "pattern":  { "legacyCode": "^[A-Z]{3}-\\d+$" },
  "semantic": { "id": "isUuid", "count": "greaterThan(0)" }
}
```

Processing order: `semantic` fields are validated and removed first, then `pattern`, then `ignore`. The structural diff only sees fields not claimed by any matcher.

---

## Assertions: `assert`

`matcher.assert` states facts about the response that exact values, `pattern` and the named matchers cannot: that a `Location` starts with `/api/user/`, that a status is one of two values, that a list has exactly 3 items, that every item's age is above 18, that an id equals a value an earlier test extracted. Each entry is a JSONPath over the response as one document — `$.body...`, `$.headers.<lower-case name>`, `$.statusCode`, the same paths `extract` uses — and one or more operators written as sibling keys:

```yaml
matcher:
  mode: subset
  assert:
    - path: $.headers.location
      startsWith: /api/user/
    - path: $.body.age
      gte: 1
      lt: 100                     # several operators in one entry must all hold
    - path: $.body.id
      eq: "{{userId}}"            # a variable keeps its type: the number 42 is compared with the number 42
    - path: $.body.status
      in: [done, failed]
    - path: $.body.items
      count: 3
    - path: $.body.items[*].age
      each: true                  # the path selects several values; every one must satisfy the operators
      gt: 18
    - path: $.body.deletedAt
      exists: false
```

| Operator | Holds when | Operand |
|---|---|---|
| `exists` | the path selects a value (`true`) or none (`false`); the operand is required, there is no default | `true` / `false` |
| `eq`, `ne` | the value equals / differs from the operand — JSON type and value, so `42` is not `"42"` | any |
| `gt`, `gte`, `lt`, `lte` | the number compares as stated; any other type fails naming the type | number |
| `contains` | a text contains the operand, or an array has it as an element | text, number or boolean |
| `in` | the value equals one of the operands | list |
| `matches` | the value's text matches the regular expression | text |
| `startsWith`, `endsWith` | the text starts / ends with the operand (ordinal, case-sensitive) | text |
| `count` | the array has this many elements | whole number |

- **A path that selects several values** (`[*]`, `..`, a filter) needs `each: true`; without it the test fails with an error naming the path and the number of values (only a response shows it, so a [retried](./test-file-format.md#retry-delays-and-timeouts) test stops on the attempt that sees it). With `each`, zero selected values pass — use `count` or `exists` when something must be there.
- **A body value an assertion judges leaves the exact comparison**, on both sides, like a `semantic` field: no need to list it, `ignore` it or give it a placeholder (a placeholder you do write is not compared). A test that checks a response only through assertions writes `body: {}` and `mode: subset`; for a response that is a list, write one `{}` per element (`body: [ {}, {} ]`), because the length is always compared. Header and status assertions never touch the body comparison.
- **Operators are checked before the request**: an unknown one (`startWith`) fails naming it and listing the valid ones; so does a wrong operand (`gt: many`), a missing `path` or an entry with no operator.
- **Failures** read `Assert $.body.name startsWith "Bo": expected it to start with "Bo", actual "Alice"`, and under `each` add where: `(at $.body.items[1].age)`.
- **With `api.retry`, a failed assertion sends the request again.** The assertions are part of the verification a retried test repeats until it passes, so they work as the poll condition — see [Retry, delays and timeouts](./test-file-format.md#retry-delays-and-timeouts) and [Test work that settles later](./testing-asynchronous-work.md).
- `$.bodyText` is the raw response text of any body kind; an XML body is converted to JSON first (leaves are strings, see [Non-JSON responses](./test-file-format.md#non-json-responses)).
- A date-like text stays text, so `startsWith`, `contains` and `matches` work on it as on any string; `isIsoDateTime` checks its shape.
- **Numbers are compared as numbers**; two whole numbers exactly, however large (an id above 2^53 is not rounded). A text operator or a `pattern` sees a number's shortest form: `12.50` in the response is `12.5`, `10.0` is `10`. A number with a fraction part is not equal to the same whole number: against a response `10.0`, a `body` value `10` fails, `eq: 10` fails and `gte: 10` passes.
- **`$.headers.<name>` holds the header's first value.** A header .NET splits into several values (`Vary: Accept, Accept-Encoding`, `Cache-Control`) is the first one here; `api.response.headers` compares all of them joined with `", "`.

📄 Live example: [`User.IntegrationTests/TestCase/14-assertions.yaml`](../example/User.IntegrationTests/TestCase/14-assertions.yaml)

---

## Relaxed matching: `mode` and `arrayOrder`

By default a response must equal the expectation: every field the service adds fails the test, and arrays are compared position by position. Two settings in `matcher` relax that — per test, or for a whole suite (see [`matcher` defaults](./suite-setup.md#matcher-defaults)):

```yaml
matcher:
  mode: subset        # strict (default) | subset
  arrayOrder: any     # ordered (default) | any
```

**`mode: subset`** ignores fields the response has and the expectation does not mention, at every depth, including inside array elements. Everything the expectation does name must be there with an equal value; an expected field the response lacks (even an expected `null`) fails. **Arrays keep their length**: an extra element is still a failure. An expected body of `{}` therefore matches any object — keep `strict` if you mean "an empty object".

**`arrayOrder: any`** matches arrays as multisets, in both modes: order is ignored, duplicates are counted (`[1, 1, 2]` does not match `[1, 2, 2]`), and nested arrays and objects are handled the same way. With `subset`, an expected element is matched to an actual element under subset rules.

```yaml
# /api/examples/1 returns users 11..14. Ids and names only, in any order:
body:
  - { id: 14, name: Fourteen }
  - { id: 11, name: Eleven }
  - { id: 13, name: Thirteen }
  - { id: 12, name: Twelve }
matcher: { mode: subset, arrayOrder: any }
```

The defaults can be written out. `mode: strict` and `arrayOrder: ordered` say "compare exactly, in this order" even in a suite whose `matcher:` defaults in `suite.config.yaml` relax matching, because a test's own setting wins over the suite's:

```yaml
matcher:
  mode: strict
  arrayOrder: ordered
```

- `ignore`, `pattern` and `semantic` keep working in both modes, and run before the comparison.
- **Failures stay field-level.** An expected element with no exact counterpart is paired with the response element that shares the most values, and the difference is shown field by field, after a line that names the element (`expected element {"id":1,"n":"a"} has no exact counterpart; its closest match in the response is {"id":1,"n":"X"}`, then `[0].n  expected "a"  actual "X"`). An element that has no similar counterpart is reported on its own: `Array 'items': expected element has no counterpart in the response: {"id":3}`, or `the response has an element that was not expected`.
- **A moved element** in the default position-by-position comparison is named: `an element moved: response position 0, expected position 2`, so a reordered array is not reported as a cascade of changed ids. Set `arrayOrder: any` if the order does not matter.
- An unknown value (`mode: loose`) fails when the file is loaded, naming the key and the allowed values.

📄 Live example: [`User.IntegrationTests/TestCase/13-subset-and-array-order.yaml`](../example/User.IntegrationTests/TestCase/13-subset-and-array-order.yaml)

---

## Header matchers

`matcher.headers` applies `pattern` and `semantic` to **response headers** instead of body fields. Keys are header names (case-insensitive); the rules reuse the same regular expressions and the same matcher registry, built-in and custom, as the body rules:

```yaml
matcher:
  headers:
    pattern:
      Location: '^/api/user/\d+$'
    semantic:
      X-Request-Id: isUuid
```

A header named here is validated by its rule alone, and a rule for a header the response does not carry fails as missing. Header values are text: matchers that need a number (`greaterThan`, `lessThan`) do not apply. See [Response headers](./test-file-format.md#response-headers).

---

## Custom matchers

For domain-specific assertions (e.g., proprietary ID formats, enum values), register additional matchers in your fixture. Custom matchers follow the same `name` or `name(param)` syntax in the DSL.

**`SemanticMatcherFunc` signature:**

```csharp
// Return null on success; return a failure message string on failure
public delegate string? SemanticMatcherFunc(JToken value, string? parameter);
```

**Registration in fixture setup (bootstrapped path):**

```csharp
_suite = SuiteBootstrapper.ForIntegration("suite.config.yaml",
    customMatchers: new Dictionary<string, SemanticMatcherFunc>
    {
        ["isDomainId"] = (token, _) =>
            token.Value<string>()?.StartsWith("DOM-") == true
                ? null
                : "Expected domain ID format DOM-{n}"
    });
```

**Usage in DSL:**

```json
"matcher": {
  "semantic": {
    "domainRef": "isDomainId"
  }
}
```

**Constraints:**
- Custom matcher names must not conflict with built-in names — an attempt throws `ArgumentException` before any HTTP call.
- Custom matchers are scoped to the suite where they are registered.

---

## Quick reference

| Matcher | Type | Example |
|---|---|---|
| `ignore` | Remove field from diff | `"ignore": ["id", "createdAt"]` |
| `pattern` | Regex validation | `"pattern": { "id": "^[0-9]+$" }` |
| `*` segment | Match field across every array element | `"ignore": ["errors__*__path"]` |
| `headers.pattern` / `headers.semantic` | Validate a response header | `"headers": { "pattern": { "Location": "^/api/" } }` |
| `isUuid` | UUID format | `"id": "isUuid"` |
| `isIsoDate` | Date only | `"dob": "isIsoDate"` |
| `isIsoDateTime` | Datetime with/without tz | `"createdAt": "isIsoDateTime"` |
| `isEmail` | Email format | `"email": "isEmail"` |
| `isNull` | JSON null | `"deletedAt": "isNull"` |
| `isNotNull` | Not null | `"id": "isNotNull"` |
| `isEmpty` | Empty string / array / object | `"errors": "isEmpty"` |
| `isNotEmpty` | Non-empty string / array / object | `"items": "isNotEmpty"` |
| `greaterThan(n)` | Numeric > n | `"count": "greaterThan(0)"` |
| `lessThan(n)` | Numeric < n | `"age": "lessThan(150)"` |
| `hasLength(n)` | Exact length | `"zip": "hasLength(5)"` |
| `hasLength(min,max)` | Length within range (inclusive) | `"name": "hasLength(1,100)"` |
| `contains(x)`, `startsWith(x)`, `oneOf(a,b)` | Text or choice checks | `"role": "oneOf(admin,user)"` |
| `isUrl`, `isBoolean` | URL / boolean type | `"site": "isUrl"` |
| `assert` | JSONPath + operators over body, headers, status | `"assert": [{ "path": "$.body.age", "gt": 18 }]` |
| Custom | Domain-specific | `"ref": "isDomainId"` |
