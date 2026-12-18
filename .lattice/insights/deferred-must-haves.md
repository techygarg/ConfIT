# Deferred must-haves

What the must-have run did **not** deliver, and why. An item here is a decision for you, not an oversight. Nothing in the 14 delivered features was skipped or weakened; the one open item is a sub-item of MOCK-002.

| Item | Feature | Status | Reason | Question for you |
|---|---|---|---|---|
| WireMock response templating (the flag that lets a stub body use `{{request.path}}`-style expressions) | MOCK-002 | **Deferred** (as the roadmap planned) | WireMock's templating uses the same `{{ ... }}` delimiters as ConfIT's own variable injection into mock bodies, so enabling it would make one syntax mean two things: a stub body containing `{{userId}}` would be rewritten by ConfIT first, and anything it leaves would be evaluated by WireMock. | Do you want templating at all? If so, the likely shape is an explicit opt-in per stub (`templating: true`) with a different escape rule, which needs a design decision about which engine owns `{{ }}` in that stub. |

## Scope notes (delivered, but not exactly as first planned)

- **MOCK-002 faults** are delivered, implemented with this library's own provider rather than WireMock's built-in fault types, because those do not drop the connection on WireMock.Net 2.8.0 (they answer a normal 200). No connection-reset (RST) fault is offered. See `.lattice/insights/decisions-for-review.md` (MOCK-002).
- **MOCK-001 sequencing** uses a library-owned counter rather than WireMock scenarios; same behaviour, no determinism risk. See the same file (MOCK-001).
