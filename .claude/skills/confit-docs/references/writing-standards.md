# Writing standards

These replace the conventions that used to live in `doc/doc-strategy.md`. They exist so that a page written in March and one written in June read as the same documentation.

## Voice and shape

- **Feature first, not API first.** Lead with the problem the reader has and the DSL they write. Class and method names come later, and only where the reader will touch them (extension points, overrides).
- **Say why before how.** One or two sentences on why the capability exists, then the syntax. A reader who understands the reason can guess the edge cases.
- **Second person, present tense, plain words.** "A step is skipped, not failed, when a variable it uses was never defined." No marketing language, no "simply", no "powerful".
- **State every default and every limit.** If a value has a default, name it; if two settings conflict, say which wins or that it is an error.
- **Name the surprising behaviour in its own bullet.** Anything a reader would not guess (a delay not counted in the duration, a hook running once per fixture instance) gets its own line, not a clause in a paragraph.
- **One concept per page** (`page-ownership.md`). Link instead of repeating. Pages stay under 500 lines.

## Snippets

- **DSL snippets are YAML.** New example files are YAML and so are the docs' newer sections. Existing JSON snippets stay; convert one only when you are rewriting that section anyway, and keep JSON where the section's subject is the JSON format (`test-file-format.md`, "JSON Format").
- **`suite.config.yaml` is YAML.** C# appears only for fixtures, test classes and extension points.
- **Use real syntax.** Copy from an example file and trim; don't write a snippet that no suite has run. Trim with `# ...` comments or by omitting fields that don't matter, and keep every key you show valid.
- **Block style, two spaces.** Flow style (`{ a: 1 }`) only for a trivially short mapping.
- **Fence languages are set** (`yaml`, `json`, `csharp`, `bash`, `xml`, `graphql`); output is a plain fence.

## Live examples

- Every section that introduces a capability ends with `📄 Live example: [`<path>`](<relative link>)`, pointing at a real file under `example/`. Use this exact form so it can be searched and checked.
- Link the file that best shows the capability. Where the same capability has a component and an integration file, link the one the section's context matches (mock features: the component suite; real-service features: the integration suite) and name the twin in a sentence if it helps.
- Open the file before linking it, and confirm it shows what the text claims. A link that merely exists is not evidence.
- If no example exists, build one (`example-building.md`): a passing example in the component and integration suites that demonstrates the capability, proven by the make targets. Never write a snippet that pretends to be an example.
- **Failure output can't have a live example**, because example suites must pass. Link the unit test that pins the message instead, labelled `📄 Pinned by:` (for instance `test/ConfIT.UnitTest/Pipeline/RetryPipelineTests.cs`).

## Quoting messages

- Quote failure and error messages verbatim, in a plain fence, after finding them in `src/` or a test (`grep -rn "<fragment>" src test`). Say which test pins the text when there is one.
- Where part of a message varies (a test name, a duration), show it as it would appear and keep the stable words exact. Never "tidy" a message.

## Links and anchors

- Relative links only (`./other.md#anchor`, `../example/...`). The script checks every one, including anchors, so a renamed heading breaks something visibly.
- Anchors follow the heading text (lower case, punctuation dropped, spaces to hyphens; an em dash leaves a double hyphen). After renaming a heading, search for links to the old anchor.
- Link text says where it goes ("[Retry, delays and timeouts](./test-file-format.md#retry-delays-and-timeouts)"), not "here".

## Tables and lists

- A table for things that share columns (operators, generators, config keys); a list for rules. Don't use a table to hold sentences.
- Reference tables are complete: if the source has thirteen operators, the table has thirteen rows. The script enforces this for the vocabulary it reads from the code.

## What not to put in the docs

- Internal types a consumer never touches (the internals are described in `CLAUDE.md` and `.lattice/`).
- Planning or progress notes (`doc-strategy.md` is a pointer, not a status board).
- Claims you didn't verify. If you could not run it, say "not verified" in the report, not in the page.
