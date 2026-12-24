#!/usr/bin/env python3
"""
check-testcases.py — static validation of ConfIT test definition files.

Catches, without a build or a test run, the errors ConfIT raises at load time or on the
first failing assertion:

  * depends: naming an unknown test, a later test, or a test in another file; two files that
    name a test alike and both store a variable of the same name
  * {{variables}} that are never extracted, extracted later, or ambiguous; unknown {{$generators}}
  * graphql blocks with neither query nor queryFromFile
  * bodyFromFile / queryFromFile pointing at a file that does not exist
  * `mock.strict: true` or a `verify`, in a suite that runs no mock server (an integration suite, or a
    component suite with no component.mock.url): ConfIT fails the test before its request. Mock responses
    with an unknown fault or an impossible combination (body with bodyText, fault with a body, ...),
    and verify blocks with no count
  * unknown semantic matchers, assertion operators and matcher mode / arrayOrder values, and
    assertion operands of the wrong kind
  * an HTTP method ConfIT cannot send (a request, or a stub that has a response), a stub request with
    no method or path, and an invalid regular expression in matcher.pattern, matcher.headers.pattern
    or an assert `matches`
  * api.retry, delayBeforeMs / delayAfterMs and request.timeoutMs values that are not whole numbers
  * a source file of the library this tool reads that is there but yields no names (the tool no
    longer fits it)

and warns about:

  * a key that no class of src/ConfIT/Model or Config has (matcher.ignores), with the nearest known
    name; free-form maps (body, headers, vars, extract, pattern, semantic, ...) are not looked into
  * a digit segment in a semantic path (an object key such as errors__404 is valid; an array element
    is written items[0]) and an assert path that may select several values and has no `each`
  * a regular expression holding {{...}} that is invalid as written (it is filled in first)
  * a `mock:` block in a suite that runs no mock server (ConfIT ignores the stubs, so the test calls the real
    dependency), a mock response with no statusCode and no fault (the stub answers `HTTP/1.1 0`, which an HTTP
    client refuses), a bodyText that is not text, and a test name used in two files (ConfIT runs both; it is an
    error only when both store a variable of the same name)

  * a 2xx response other than 204 with no expected body — an omitted body expects an EMPTY
    response, so the test fails when the service sends one (a 204 normally has none)
  * untagged tests in a suite that filters by tag

Whether the files reach the output directory (csproj registration, ConfIT's build targets) is
verify-suite.sh's job, not this script's.

Usage:
    python3 check-testcases.py [TEST_PROJECT_DIR]      # defaults to the current directory

Exit code 1 when any ERROR is reported; warnings never fail the run. An ERROR is reported only where ConfIT itself
rejects the file. Case is folded only where ConfIT folds it: a key bound to a model property, the HTTP method,
matcher mode / arrayOrder and fault names; `api`, `api.request`, `api.response`, `depends`, operators, matcher names
and generators are read with case. YAML is read the way ConfIT reads it:
unquoted scalars are true/false, null, numbers or text (never yes/no/on/off, dates, 0x1F or 1_000), `<<` is a plain
key and a key written twice is a warning. PyYAML is used when installed; otherwise a bundled subset reader handles
the YAML dialect the ConfIT DSL uses, and says "cannot read this" (a warning) apart from "ConfIT rejects this" (an
error). tools/test_check_testcases.py tests both readers.
"""

import json
import os
import re
import sys

# ------------------------------------------------------------------------------------------ YAML reading
#
# ConfIT reads YAML with YamlDotNet (Reader/YamlConverter.cs): only true / false (three spellings each), null,
# whole numbers and decimals are anything but text, and a quoted text is always text. YAML 1.1's yes/no/on/off,
# dates, 0x1F and 1_000 stay text there, so both readers below give those scalars the same value.


class YamlError(Exception):
    """A YAML text that could not be read. `invalid` is True when ConfIT rejects the text too, so the file is wrong;
    False when only this small reader cannot read it, which says nothing about the file. `uncertain` is True when
    PyYAML also refuses the text, but for a reason ConfIT's own reader is known not to share (see PYYAML_ONLY)."""

    def __init__(self, message, invalid=False, uncertain=False):
        super().__init__(message)
        self.invalid = invalid
        self.uncertain = uncertain


def is_error(exc, path=""):
    """Whether a file that could not be read is a mistake in the file (an ERROR) or only a limit of the readers (a
    WARNING): JSON that does not parse, a text ConfIT rejects, or one PyYAML refuses for a reason it does not share
    with ConfIT's reader is not a limit; one only the small reader cannot read, without PyYAML to say so, is."""
    return (path.lower().endswith(".json") or getattr(exc, "invalid", False)
            or (has_pyyaml() and not getattr(exc, "uncertain", False)))


INT64_MIN, INT64_MAX = -(2 ** 63), 2 ** 63 - 1
_WHOLE = re.compile(r"^[+-]?[0-9]+$")
_LEADING_ZERO = re.compile(r"^[+-]?0[0-9]+$")                      # YamlDotNet reads 010 as octal, and rejects 08
_DECIMAL = re.compile(r"^[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$")
_NOT_A_NUMBER = re.compile(r"^[+-]?(?:nan|infinity)$", re.IGNORECASE)   # .NET parses these as a number it then cannot write


def _fit_long(value):
    return value if INT64_MIN <= value <= INT64_MAX else float(value)


def plain_scalar(text):
    """The value ConfIT gives an unquoted scalar: YamlConverter's ScalarTypeResolver, then YamlDotNet's null."""
    if text in ("", "~", "null", "Null", "NULL"):
        return None
    if text in ("true", "True", "TRUE"):
        return True
    if text in ("false", "False", "FALSE"):
        return False
    if _NOT_A_NUMBER.match(text):
        raise YamlError("'%s' is read as a number ConfIT cannot handle, and the file is rejected — quote it" % text,
                        invalid=True)
    if _LEADING_ZERO.match(text):
        digits = text.lstrip("+-")
        if set(digits) & set("89"):
            raise YamlError("'%s' starts with 0, so it is read as an octal number, and 8 and 9 are not octal digits: "
                            "ConfIT rejects the file — quote it" % text, invalid=True)
        value = int(digits, 8)
        return _fit_long(-value if text[0] == "-" else value)
    if _WHOLE.match(text):
        return _fit_long(int(text))
    if _DECIMAL.match(text):
        return float(text)
    return text


_ESCAPES = {"0": "\0", "a": "\a", "b": "\b", "t": "\t", "\t": "\t", "n": "\n", "v": "\v", "f": "\f", "r": "\r",
            "e": "\x1b", " ": " ", '"': '"', "/": "/", "\\": "\\", "N": "\x85", "_": "\xa0", "L": "\u2028",
            "P": "\u2029"}
_HEX_ESCAPES = {"x": 2, "u": 4, "U": 8}


def read_quoted(text, pos):
    """text[pos] opens a quoted text. Returns (the text, the position after its closing quote). A double-quoted
    text reads the YAML escapes and rejects any other (\\d), as ConfIT does; a single-quoted one reads '' as '."""
    quote, pos, buf = text[pos], pos + 1, []
    while pos < len(text):
        ch = text[pos]
        if quote == '"' and ch == "\\" and pos + 1 < len(text):
            escape = text[pos + 1]
            if escape in _ESCAPES:
                buf.append(_ESCAPES[escape])
                pos += 2
            elif escape in _HEX_ESCAPES:
                width = _HEX_ESCAPES[escape]
                digits = text[pos + 2: pos + 2 + width]
                if len(digits) != width or not re.match(r"^[0-9A-Fa-f]+$", digits) or int(digits, 16) > 0x10FFFF:
                    raise YamlError("\\%s in a double-quoted text needs %d hex digits" % (escape, width), invalid=True)
                buf.append(chr(int(digits, 16)))
                pos += 2 + width
            else:
                raise YamlError("'\\%s' is not a YAML escape in a double-quoted text, and ConfIT rejects the file; "
                                "write \\\\ for one backslash or use single quotes" % escape, invalid=True)
            continue
        if ch == quote:
            if quote == "'" and text[pos + 1: pos + 2] == "'":
                buf.append("'")
                pos += 2
                continue
            return "".join(buf), pos + 1
        buf.append(ch)
        pos += 1
    raise YamlError("a quoted text is not closed on this line (it may continue on the next, which this reader "
                    "does not follow)")


def _opens_quote(text, i):
    """A quote starts a quoted text only at the start of a value, so the apostrophe in `it's` does not."""
    return i == 0 or text[i - 1] in " \t[{,"


def _end_of_quoted(text, i):
    try:
        return read_quoted(text, i)[1]
    except YamlError:
        return len(text)


def _strip_comment(line):
    i = 0
    while i < len(line):
        ch = line[i]
        if ch in "\"'" and _opens_quote(line, i):
            i = _end_of_quoted(line, i)
            continue
        if ch == "#" and (i == 0 or line[i - 1] in " \t"):
            return line[:i].rstrip()
        i += 1
    return line.rstrip()


def _split_key(text):
    """Split 'key: value' at the first structural colon. Returns (key, rest) or None."""
    i, depth = 0, 0
    while i < len(text):
        ch = text[i]
        if ch in "\"'" and _opens_quote(text, i):
            i = _end_of_quoted(text, i)
            continue
        if ch in "{[":
            depth += 1
        elif ch in "}]":
            depth -= 1
        elif ch == ":" and depth == 0 and (i + 1 == len(text) or text[i + 1] in " \t"):
            key = text[:i].strip()
            if len(key) >= 2 and key[0] in "\"'" and key[0] == key[-1]:
                key = read_quoted(key, 0)[0]
            return key, text[i + 1:].strip()
        i += 1
    return None


def _check_plain_value(text, lineno, item=False):
    """A plain (unquoted) value that YamlDotNet refuses: the mistakes a test author really makes."""
    where = "line %d: " % lineno
    if text[0] in "@`%":
        raise YamlError("%s a value cannot start with %s — quote it" % (where, text[0]), invalid=True)
    if item and text.startswith("?"):
        raise YamlError("%s a complex key ('%s') is not read by this reader" % (where, text))
    if text in ("-", "?") or text.startswith(("- ", "? ")):
        raise YamlError("%s '%s' is not allowed after a key on the same line" % (where, text), invalid=True)
    if text[0] in "&*":
        raise YamlError("%s '%s' is not an anchor or an alias" % (where, text), invalid=True)
    if text.startswith("!!"):
        raise YamlError("%s the tag in '%s' is not read by this reader" % (where, text))
    if text[0] == "!":
        raise YamlError("%s '%s' starts with an unknown tag, and ConfIT rejects it — quote the value" % (where, text),
                        invalid=True)
    if text[0] in "|>":
        raise YamlError("%s '%s' is not a block scalar header" % (where, text), invalid=True)
    if re.search(r":(\s|$)", text):
        raise YamlError("%s a plain value cannot contain ': ' (or end with ':') — quote it, as in '%s'"
                        % (where, text.replace("'", "''")), invalid=True)


def _parse_flow(text, pos=0, top=False, anchors=None):
    """Parse a single-line flow collection or scalar. Returns (value, next_pos).

    `top` marks a value that is not inside a flow collection, where a plain scalar runs to end of
    line — `hasLength(1, 100)` must not be truncated at the comma. `anchors` holds the anchors defined so far, for
    the `&name` and `*name` that may sit inside a flow collection.
    """
    anchors = {} if anchors is None else anchors
    while pos < len(text) and text[pos] in " \t":
        pos += 1
    if pos >= len(text):
        return None, pos
    if text[pos] in "&*" and not top:
        end = pos + 1
        while end < len(text) and text[end] not in " \t,{}[]":
            end += 1
        name = text[pos + 1:end]
        if text[pos] == "*":
            if name not in anchors:
                raise YamlError("unknown alias '*%s'" % name, invalid=True)
            return json.loads(json.dumps(anchors[name])), end
        value, pos = _parse_flow(text, end, top, anchors)
        anchors[name] = value
        return value, pos
    if text[pos] == "{":
        out, pos = {}, pos + 1
        while True:
            while pos < len(text) and text[pos] in " \t,":
                pos += 1
            if pos < len(text) and text[pos] == "}":
                return out, pos + 1
            if pos >= len(text):
                raise YamlError("unterminated flow mapping")
            key, pos = _parse_flow_scalar(text, pos, stop=":,}", plain_as_text=True)
            if pos < len(text) and text[pos] in ",}":
                out[str(key)] = None                                 # {a, b: 1}: a has no value
                continue
            while pos < len(text) and text[pos] in " \t:":
                pos += 1
            val, pos = _parse_flow(text, pos, anchors=anchors)
            out[str(key)] = val
    if text[pos] == "[":
        out, pos = [], pos + 1
        while True:
            commas = 0
            while pos < len(text) and text[pos] in " \t,":
                commas += text[pos] == ","
                pos += 1
            if commas > (1 if out else 0):
                raise YamlError("a flow sequence has an empty element (two commas in a row, or a leading one)",
                                invalid=True)
            if pos < len(text) and text[pos] == "]":
                return out, pos + 1
            if pos >= len(text):
                raise YamlError("unterminated flow sequence")
            val, pos = _parse_flow(text, pos, anchors=anchors)
            out.append(val)
    return _parse_flow_scalar(text, pos, stop="" if top else ",}]")


def _parse_flow_scalar(text, pos, stop, plain_as_text=False):
    if text[pos] in "\"'":
        return read_quoted(text, pos)
    start = pos
    while pos < len(text) and text[pos] not in stop:
        pos += 1
    if stop and any(c in text[start:pos] for c in "[{"):
        chunk = text[start:pos].strip()
        # A text that merely holds a bracket is rejected by ConfIT; one that starts with one is a collection used as a
        # key ({{var}}), which ConfIT reads as something nobody meant and this reader does not follow.
        raise YamlError("'%s' inside { } or [ ] holds [ or { — quote it" % chunk, invalid=chunk[:1] not in "[{")
    raw = text[start:pos].strip()
    return (raw if plain_as_text else plain_scalar(raw)), pos


class _Block:
    """Indentation-driven parser for the block YAML the ConfIT DSL uses."""

    def __init__(self, text):
        self.lines = []
        for n, raw in enumerate(text.splitlines(), start=1):
            body = _strip_comment(raw)
            if not body.strip():
                continue
            lead = body[:len(body) - len(body.lstrip(" \t"))]
            if lead.startswith("\t"):
                raise YamlError("line %d: a tab cannot indent a line — use spaces" % n, invalid=True)
            if "\t" in lead:
                raise YamlError("line %d: a tab inside the indentation is not read by this reader" % n)
            self.lines.append({"n": n, "indent": len(lead), "text": body.strip()})
        self.anchors = {}
        self.lineno = {}
        self.repeated = []

    def parse(self):
        if not self.lines:
            return {}
        value, idx = self.block(0, self.lines[0]["indent"])
        if idx != len(self.lines):
            raise YamlError("line %d: unexpected indentation" % self.lines[idx]["n"])
        return value

    def block(self, idx, indent):
        if self.lines[idx]["text"] == "-" or self.lines[idx]["text"].startswith("- "):
            return self.sequence(idx, indent)
        return self.mapping(idx, indent)

    def mapping(self, idx, indent):
        out = {}
        while idx < len(self.lines) and self.lines[idx]["indent"] == indent:
            line = self.lines[idx]
            if line["text"].startswith("- "):
                break
            split = _split_key(line["text"])
            if split is None:
                raise YamlError("line %d: expected 'key: value'" % line["n"])
            key, rest = split
            if line["text"][0] in "@`%":
                raise YamlError("line %d: a key cannot start with %s — quote it" % (line["n"], line["text"][0]),
                                invalid=True)
            if key in out:
                self.repeated.append((key, line["n"]))
            value, idx = self.value(rest, idx + 1, indent, line["n"])
            out[key] = value
            self.lineno.setdefault(id(out), {})[key] = line["n"]
        return out, idx

    def sequence(self, idx, indent):
        out = []
        while idx < len(self.lines) and self.lines[idx]["indent"] == indent:
            line = self.lines[idx]
            if not (line["text"] == "-" or line["text"].startswith("- ")):
                break
            rest = line["text"][2:].strip() if line["text"] != "-" else ""
            if not rest:
                idx += 1
                if idx < len(self.lines) and self.lines[idx]["indent"] > indent:
                    value, idx = self.block(idx, self.lines[idx]["indent"])
                else:
                    value = None
                out.append(value)
                continue
            # Item content sits on the dash line: re-enter with a virtual line at indent + 2.
            self.lines[idx] = {"n": line["n"], "indent": indent + 2, "text": rest}
            if rest.startswith("- "):
                value, idx = self.sequence(idx, indent + 2)
            elif _split_key(rest) is not None:
                value, idx = self.mapping(idx, indent + 2)
            else:
                value, idx = self.value(rest, idx + 1, indent + 2, line["n"], item=True)
            out.append(value)
        return out, idx

    def value(self, rest, idx, indent, lineno, item=False):
        anchor = None
        match = re.match(r"^&(\S+)\s*(.*)$", rest)
        if match:
            anchor, rest = match.group(1), match.group(2).strip()
        alias = re.match(r"^\*(\S+)$", rest)
        if alias:
            if alias.group(1) not in self.anchors:
                raise YamlError("line %d: unknown alias '*%s'" % (lineno, alias.group(1)), invalid=True)
            return json.loads(json.dumps(self.anchors[alias.group(1)])), idx

        if re.match(r"^[|>]([1-9][+-]?|[+-][1-9]?)?$", rest) and rest not in ("|", "|-", "|+", ">", ">-", ">+"):
            raise YamlError("line %d: the block scalar header '%s' is not read by this reader" % (lineno, rest))
        if rest in ("|", "|-", "|+", ">", ">-", ">+"):
            buf, fold = [], rest[0] == ">"
            base = None
            while idx < len(self.lines) and self.lines[idx]["indent"] > indent:
                if base is None:
                    base = self.lines[idx]["indent"]
                buf.append(" " * max(0, self.lines[idx]["indent"] - base) + self.lines[idx]["text"])
                idx += 1
            value = (" " if fold else "\n").join(buf)
            if not buf:
                pass
            elif rest.endswith("-"):
                value = value.rstrip("\n")
            else:
                value += "" if fold else "\n"
        elif rest == "":
            if idx < len(self.lines) and self.lines[idx]["indent"] > indent:
                value, idx = self.block(idx, self.lines[idx]["indent"])
            else:
                value = None
        elif rest[0] in "{[\"'":
            try:
                value, pos = _parse_flow(rest, top=True, anchors=self.anchors)
            except YamlError as error:
                raise YamlError("line %d: %s" % (lineno, error), error.invalid)
            if rest[pos:].strip():
                raise YamlError("line %d: unexpected text after the value: '%s'" % (lineno, rest[pos:].strip()),
                                invalid=True)
        else:
            _check_plain_value(rest, lineno, item)
            value = plain_scalar(rest)

        if anchor:
            self.anchors[anchor] = value
        return value, idx


# Python's re rejects these .NET forms (named groups, \p{..} classes, inline flags mid-pattern); every other re.error,
# such as an unterminated group or nothing to repeat, is a mistake .NET rejects too.
DOTNET_ONLY_REGEX = ("bad escape", "unknown extension", "global flags not at the start")
DOTNET_CONSTRUCTS = ("(?<", "(?'", "(?-", "(?>", "\\p", "\\k")      # forms .NET reads and Python does not


def regex_problem(path, name, report, where, regex):
    """A regular expression ConfIT would reject. One that holds {{variable}} is filled in before ConfIT looks at it, so
    as written it can only be a warning; an empty one is not checked (PatternRules skips it)."""
    if blank(regex):
        return
    try:
        re.compile(str(regex))
    except re.error as error:
        if "{{" in str(regex):
            report.warn(path, name, "%s: '%s' is not a valid regular expression as written (%s); {{...}} is filled "
                                    "in before it is checked" % (where, regex, error))
        elif any(marker in str(error) for marker in DOTNET_ONLY_REGEX) or any(c in str(regex) for c in DOTNET_CONSTRUCTS):
            report.warn(path, name, "%s: Python cannot read '%s' (%s); .NET, which runs it, also accepts named groups, "
                                    "\\p{..} and inline flags — check it" % (where, regex, error))
        else:
            report.error(path, name, "%s: '%s' is not a valid regular expression (%s)" % (where, regex, error))


def has_pyyaml():
    try:
        import yaml  # noqa: F401
        return True
    except ImportError:
        return False


def _pyyaml_loader(yaml):
    """A PyYAML loader that reads scalars the way ConfIT does: no YAML 1.1 yes/no/on/off, dates, 0x1F or 1_000, `<<`
    is a plain key (ConfIT does not merge), a key is its text, and a key written twice is noted."""

    class ConfitLoader(yaml.SafeLoader):
        yaml_implicit_resolvers = {}

        def __init__(self, stream):
            super().__init__(stream)
            self.repeated = []

        def flatten_mapping(self, node):
            return None

        def construct_yaml_str(self, node):
            return plain_scalar(node.value) if node.style is None else node.value

        def construct_mapping(self, node, deep=False):
            mapping = {}
            for key_node, value_node in node.value:
                key = key_node.value if isinstance(key_node, yaml.ScalarNode) else self.construct_object(key_node, deep=True)
                if key in mapping:
                    self.repeated.append((key, key_node.start_mark.line + 1))
                mapping[key] = self.construct_object(value_node, deep=deep)
            return mapping

    ConfitLoader.add_constructor("tag:yaml.org,2002:str", ConfitLoader.construct_yaml_str)
    return ConfitLoader


# What PyYAML refuses and YamlDotNet reads, both in ordinary test files: a `?` in an unquoted text inside { } or [ ]
# (`path: /x?page=2`), and a tab before a comment or after a colon. When PyYAML refuses a text, the small reader is
# asked; only if it cannot read it either do these complaints decide between a warning and an error.
PYYAML_ONLY = re.compile(r"found character '\\t' that cannot start any token|expected ',' or '[}\]]', but got '\?'")


def _bundled_reader(text):
    # A leading document marker (---), after any blank or comment lines, is not part of the mapping.
    lines = text.splitlines()
    first = next((i for i, line in enumerate(lines) if line.strip() and not line.lstrip().startswith("#")), None)
    if first is not None and lines[first].strip() == "---":
        del lines[first]
    reader = _Block("\n".join(lines))
    return reader.parse(), reader.repeated


def _read_what_pyyaml_refuses(text, complaint):
    """PyYAML's own reading failed: what the small reader makes of the text. Its value when it reads it, its verdict
    when ConfIT rejects it, else PyYAML's complaint, as a warning when it is one of the two kinds above."""
    try:
        return _bundled_reader(text)
    except YamlError as error:
        if error.invalid:
            raise
    if PYYAML_ONLY.search(str(complaint)):
        raise YamlError("PyYAML and the built-in reader cannot read it; ConfIT's own reader may (PyYAML: %s)"
                        % str(complaint).replace("\n", " ").strip(), uncertain=True)
    raise complaint


def load_yaml(text, notes=None):
    """The YAML text as ConfIT reads it; `notes` collects what ConfIT accepts silently and a test author may not
    mean (a key written twice in one mapping)."""
    try:
        import yaml
    except ImportError:
        data, repeated = _bundled_reader(text)
    else:
        loader = _pyyaml_loader(yaml)(text)
        try:
            data = loader.get_single_data()
            repeated = loader.repeated
        except yaml.YAMLError as complaint:
            data, repeated = _read_what_pyyaml_refuses(text, complaint)
        finally:
            loader.dispose()
    if notes is not None:
        notes.extend(_repeated_key_note(key, line) for key, line in repeated)
    return data


def _repeated_key_note(key, line):
    return "key '%s' is written twice in one mapping%s; ConfIT keeps the last one without a word" \
           % (key, " (line %d)" % line if line else "")


def load_json(text, notes=None):
    def pairs(items):
        seen = {}
        for key, value in items:
            if key in seen and notes is not None:
                notes.append(_repeated_key_note(key, None))
            seen[key] = value
        return seen
    return json.loads(text, object_pairs_hook=pairs)


def read_text(path, errors="strict"):
    with open(path, encoding="utf-8-sig", errors=errors) as handle:
        return handle.read()


def load_file(path, notes=None):
    text = read_text(path)
    if path.lower().endswith(".json"):
        return load_json(text, notes)
    return load_yaml(text, notes)


# ------------------------------------------------------------------------------- report

RESET, RED, YELLOW, DIM = "\033[0m", "\033[31m", "\033[33m", "\033[2m"


class Report:
    def __init__(self):
        self.items = []

    def error(self, path, test, message):
        self.items.append(("ERROR", path, test, message))

    def warn(self, path, test, message):
        self.items.append(("WARN", path, test, message))

    def print(self, root):
        colour = sys.stdout.isatty()
        by_path = {}
        for level, path, test, message in self.items:
            by_path.setdefault(path, []).append((level, test, message))
        for path in sorted(by_path):
            print("\n" + os.path.relpath(path, root))
            for level, test, message in by_path[path]:
                tag = level.ljust(5)
                if colour:
                    tag = (RED if level == "ERROR" else YELLOW) + tag + RESET
                where = (DIM + test + RESET) if colour and test else test
                print("  %s  %s%s%s" % (tag, where, "  " if test else "", message))
        errors = sum(1 for i in self.items if i[0] == "ERROR")
        warns = len(self.items) - errors
        print("\n%d error(s), %d warning(s)" % (errors, warns))
        return errors


# -------------------------------------------------------------------------- suite config


def find_suite_config(root):
    for base, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ("bin", "obj", ".git")]
        if "suite.config.yaml" in files:
            return os.path.join(base, "suite.config.yaml")
    return None


def bound_config(cfg, strays):
    """suite.config.yaml with the keys inside `component:` and each environment of `integration:` in the model's
    spelling (the section names and the environment names are read with case, so they stay as written)."""
    classes = model_classes()
    bound = dict(cfg)
    if isinstance(cfg.get("component"), dict):
        bound["component"] = bind(cfg["component"], "ComponentConfig", classes, "component", strays)
    if isinstance(cfg.get("integration"), dict):
        bound["integration"] = {
            env: bind(section, "IntegrationConfig", classes, "integration.%s" % env, strays)
            for env, section in cfg["integration"].items()}
    return bound


def read_suite(root, report):
    """Returns (kind, mock_url, folders, filter_strategy, config_path). A suite.config.yaml that cannot be read is an
    ERROR when ConfIT rejects it too (always with PyYAML, which reads what ConfIT reads); with the bundled reader it is
    a WARNING unless the text is one ConfIT rejects, because the reader may be the one that is wrong."""
    path = find_suite_config(root)
    if not path:
        return None, None, {}, None, None
    notes = []
    try:
        cfg = load_yaml(read_text(path), notes) or {}
        if not isinstance(cfg, dict):
            raise YamlError("it is not a mapping of sections (component: / integration:)", invalid=True)
    except Exception as exc:                                          # noqa: BLE001
        if is_error(exc):
            report.error(path, "", "suite.config.yaml could not be read: %s" % exc)
        else:
            if has_pyyaml():
                report.warn(path, "", "suite.config.yaml could not be read (%s); the suite-level checks are left out" % exc)
            else:
                report.warn(path, "", "the built-in YAML reader could not read suite.config.yaml (%s); the suite-level "
                                      "checks are left out — `pip install pyyaml` for a full check" % exc)
        return None, None, {}, None, path
    for note in notes:
        report.warn(path, "", note)
    strays = []
    cfg = bound_config(cfg, strays)
    for where, key, known in strays:
        report.warn(path, "", stray_key_note(where, key, known))
    if "component" in cfg:
        section = cfg["component"] or {}
        kind = "component"
    elif "integration" in cfg:
        integration = cfg["integration"] or {}
        env = os.environ.get("TEST_ENVIRONMENT") or integration.get("default")
        section = (integration.get(env) or {}) if env else {}
        kind = "integration"
    else:
        return None, None, {}, None, path
    mock = (section.get("mock") or {}).get("url")
    folders = section.get("folders") or {}
    strategy = (section.get("filter") or {}).get("strategy")
    return kind, mock, folders, strategy, path


def order_hooks(files, config_path):
    """The setup hook file first and the teardown hook file last, as the suite runs them, so a teardown step may use
    what a test extracted and a test may use what setup extracted, whatever the folders sort as."""
    if not config_path:
        return files
    try:
        cfg = load_yaml(read_text(config_path)) or {}
    except Exception:                                                 # noqa: BLE001
        return files
    if not isinstance(cfg, dict):
        return files
    cfg = bound_config(cfg, [])
    component, integration = cfg.get("component"), cfg.get("integration")
    sections = [component] if isinstance(component, dict) else []
    if isinstance(integration, dict):
        sections += [env for env in integration.values() if isinstance(env, dict)]
    base = os.path.dirname(config_path)
    setup, teardown = set(), set()
    for section in sections:
        hooks = section.get("hooks")
        if not isinstance(hooks, dict):
            continue
        if isinstance(hooks.get("setup"), str):
            setup.add(os.path.normpath(os.path.join(base, hooks["setup"])))
        if isinstance(hooks.get("teardown"), str):
            teardown.add(os.path.normpath(os.path.join(base, hooks["teardown"])))
    rank = lambda item: 0 if os.path.normpath(item[0]) in setup else 2 if os.path.normpath(item[0]) in teardown else 1
    # Hook steps run whatever the tag filter says, like teardown steps, so they need no tags.
    hooks = setup | teardown
    files = [(path, [(n, dict(c, **{"$hook": True}) if isinstance(c, dict) and os.path.normpath(path) in hooks else c)
                     for n, c in cases]) for path, cases in files]
    return sorted(files, key=rank)


# ---------------------------------------------------------------------------- discovery


TEARDOWN_KEY = "teardown"       # a file's cleanup steps: a reserved top-level key, name -> step


def is_test_file(data):
    if not isinstance(data, dict):
        return False
    tests = {k: v for k, v in data.items() if k != TEARDOWN_KEY}
    steps = data.get(TEARDOWN_KEY)
    return (
        (len(tests) > 0 or isinstance(steps, dict))
        and all(isinstance(v, dict) and "api" in v for v in tests.values())
        and (steps is None or (isinstance(steps, dict)
                               and all(isinstance(v, dict) and "api" in v for v in steps.values())))
    )


def cases_of(data):
    """The file's tests, then its teardown steps: the order they run in, and the order `depends` may look back."""
    steps = data.get(TEARDOWN_KEY) if isinstance(data.get(TEARDOWN_KEY), dict) else {}
    # A step is marked as TestReader marks it: it ignores the tag filter, so it needs no tags.
    return ([(k, v) for k, v in data.items() if k != TEARDOWN_KEY]
            + [(k, dict(v, **{"$teardown": True}) if isinstance(v, dict) else v) for k, v in steps.items()])


def bound_cases(path, cases, report):
    """The file's tests with their keys in the model's spelling; a key the model does not have is a warning."""
    classes = model_classes()
    bound = []
    for name, case in cases:
        strays = []
        bound.append((name, bind(case, "TestCase", classes, "", strays)))
        for where, key, known in strays:
            report.warn(path, name, stray_key_note(where, key, known))
    return bound


def discover(root, report):
    """Returns [(path, ordered [(name, case)])] sorted by folder then filename.

    Groups candidates by directory first: a directory with at least one file shaped like tests
    is a test directory, and any dict-shaped sibling there that is NOT correctly shaped gets
    reported instead of silently vanishing — ConfIT's own TestReader loads every file in a wired
    folder unconditionally, so a malformed sibling fails at load time, not skips quietly.
    Directories with no test-shaped file at all (fixture folders such as RequestBody/ResponseBody)
    are left alone.
    """
    by_dir = {}
    for base, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ("bin", "obj", ".git", "node_modules")]
        for name in sorted(files):
            if not name.lower().endswith((".yaml", ".yml", ".json")):
                continue
            if name in ("suite.config.yaml", "packages.lock.json") or name.startswith("appsettings"):
                continue
            path = os.path.join(base, name)
            notes = []
            try:
                data = load_file(path, notes)
            except Exception as exc:                                  # noqa: BLE001
                text = read_text(path, errors="replace")
                if re.search(r"(?:^|[{,])\s*[\"']?api[\"']?\s*:", text, re.M):
                    # ConfIT rejects broken JSON, and YAML it rejects too; a YAML text only this reader cannot read is a note.
                    if is_error(exc, path):
                        report.error(path, "", "could not parse this file: %s" % exc)
                    else:
                        if has_pyyaml():
                            report.warn(path, "", "this file could not be read (%s); it is not checked" % exc)
                        else:
                            report.warn(path, "", "the built-in YAML reader could not read this file (%s); it is not "
                                                  "checked — `pip install pyyaml` for a full check" % exc)
                        report.unreadable = getattr(report, "unreadable", 0) + 1
                continue
            for note in notes:
                report.warn(path, "", note)
            by_dir.setdefault(base, []).append((path, data))

    found = []
    for entries in by_dir.values():
        test_shaped = [(path, data) for path, data in entries if is_test_file(data)]
        if not test_shaped:
            continue
        test_paths = {path for path, _ in test_shaped}
        for path, data in entries:
            if path in test_paths or not isinstance(data, dict) or not data:
                continue
            for case_name, case in data.items():
                if not (isinstance(case, dict) and "api" in case):
                    report.error(path, case_name, "not a valid test case — missing an 'api' section")
        found += [(path, bound_cases(path, cases_of(data), report)) for path, data in test_shaped]
    return sorted(found, key=lambda item: (os.path.dirname(item[0]), os.path.basename(item[0])))


# ------------------------------------------------------------------------------- checks

VAR_REF = re.compile(r"\{\{\s*([A-Za-z_][^.{}$]*?)(?:\.([A-Za-z_][\w]*))?\s*\}\}")

# The vocabulary (matcher, generator, fault, setting and operator names, the HTTP methods and the keys of the model
# classes) is read from the library's own source, never kept in a list here, so a name added upstream never leaves
# this checker rejecting a valid test. A source that is not there (the tool run outside the repository) leaves its
# checks out; a source that is there and yields no names is an error, because the reader no longer fits the file.
LIBRARY_ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
SOURCE_PROBLEMS = {}            # source path -> what is wrong with it, reported by main()
_READ = {}                      # what was read from the source, per library root: it does not change during a run
NAME_ENTRY = r'\["([A-Za-z][A-Za-z0-9_]*)"\]\s*='


def library_names(source, pattern=NAME_ENTRY, block=None):
    """The names `pattern` finds in a library source file (inside the first match of `block`, a regex with one group,
    when given), in file order; None when the file is not there or yields none (the latter is recorded as a problem)."""
    key = (LIBRARY_ROOT, source, pattern, block)
    if key in _READ:
        return _READ[key]
    path = os.path.join(LIBRARY_ROOT, source)
    if not os.path.isfile(path):
        return None
    text = read_text(path)
    if block is not None:
        found = re.search(block, text, re.S)
        text = found.group(1) if found else ""
    names = list(dict.fromkeys(re.findall(pattern, text)))
    if not names:
        SOURCE_PROBLEMS[path] = ("no names could be read from this file (%s); the checker's reader no longer "
                                 "fits it — fix tools/check-testcases.py" % ("inside " + block if block else pattern))
        return None
    _READ[key] = names
    return names


SEMANTIC_SOURCE = "src/ConfIT/Matching/SemanticMatcher.cs"


def builtin_matchers():
    """Names from SemanticMatcher's BuiltIns dictionary, or None when the source is unavailable."""
    names = library_names(SEMANTIC_SOURCE)
    return set(names) if names else None


# {{$name}} references are validated against the dictionary in ValueGenerators.cs.
GENERATOR_SOURCE = "src/ConfIT/Variable/ValueGenerators.cs"

GEN_REF = re.compile(r"\{\{(\s*)\$([A-Za-z][A-Za-z0-9]*)(\([^}]*\))?(\s*)\}\}")


def builtin_generators():
    """Names from ValueGenerators' dictionary, or None when the source is unavailable."""
    names = library_names(GENERATOR_SOURCE)
    return set(names) if names else None


# The HTTP methods are the cases of the switch in RequestMethod.Parse, which upper-cases the text first.
METHOD_SOURCE = "src/ConfIT/Runner/RequestMethod.cs"


def request_methods():
    """Method names from RequestMethod.Parse's switch (upper case), or None when the source is unavailable."""
    return library_names(METHOD_SOURCE, r'"([A-Z]+)"\s*=>')


# ---------------------------------------------------------------------------------- the model's keys
#
# ConfIT binds a test file to the classes of src/ConfIT/Model and src/ConfIT/Config with Newtonsoft, which matches
# a key to a property without regard to case; a key no property has is ignored. The same classes give this checker
# the keys each mapping knows (a property whose type is another class is a nested mapping, anything else — a
# Dictionary, a JToken, a string — is free-form and never looked into). A few keys are read by hand before the
# binding, and those are case-sensitive: see READ_WITH_CASE.
MODEL_SOURCES = ("src/ConfIT/Model", "src/ConfIT/Config")
READ_WITH_CASE = {
    "TestCase": ("api", "depends"),         # TestCaseResolver.FromDefinition reads `api`; DependencyValidator reads `depends`
    "TestApi": ("request", "response"),     # FromDefinition reads api["request"] and api["response"]
}
HEADER_RULES_CHECKED_SEPARATELY = ("HeaderMatcher",)    # check_header_rules already names a key it does not know
CLASS_DECLARATION = re.compile(r"^\s*(?:public|internal)\s+(?:(?:sealed|abstract|static|partial)\s+)*class\s+(\w+)\s*(?::\s*(\w+))?")
PROPERTY_DECLARATION = re.compile(r"^\s*public\s+([\w<>,.?\[\] ]+?)\s+(\w+)\s*\{\s*get;\s*(?:set|init);\s*\}")
ATTRIBUTE_LINE = re.compile(r'^\s*\[(\w+)(?:\(\s*"([^"]*)"\s*\))?\]')
LIST_OF = re.compile(r"(?:List|IList|IReadOnlyList|IEnumerable)<(\w+)>")


class ModelClass:
    def __init__(self, base):
        self.base = base
        self.members = {}               # lower-case key -> (key as written in a test file, class of its value or None)
        self.open = False               # takes keys no property has (Newtonsoft's [JsonExtensionData])


def model_classes():
    """{class name: ModelClass} read from the model folders; None when they are not there."""
    if (LIBRARY_ROOT, MODEL_SOURCES) in _READ:
        return _READ[(LIBRARY_ROOT, MODEL_SOURCES)]
    classes, found = {}, False
    for folder in MODEL_SOURCES:
        for base, _, files in os.walk(os.path.join(LIBRARY_ROOT, folder)):
            for name in sorted(files):
                if name.endswith(".cs"):
                    found = True
                    _read_classes(read_text(os.path.join(base, name)), classes)
    if not found:
        return None
    for info in classes.values():       # a property's type names a class, or nothing the checker looks into
        info.members = {key: (written, kind if kind in classes else None) for key, (written, kind) in info.members.items()}
    if not classes:
        SOURCE_PROBLEMS[os.path.join(LIBRARY_ROOT, MODEL_SOURCES[0])] = (
            "no classes could be read from these folders; the checker's reader no longer fits them — "
            "fix tools/check-testcases.py")
        return None
    _READ[(LIBRARY_ROOT, MODEL_SOURCES)] = classes
    return classes


def _read_classes(text, classes):
    current, attributes = None, {}
    for line in text.splitlines():
        declared = CLASS_DECLARATION.match(line)
        if declared:
            current = classes.setdefault(declared.group(1), ModelClass(declared.group(2)))
            attributes = {}
            continue
        attribute = ATTRIBUTE_LINE.match(line)
        if attribute:
            attributes[attribute.group(1)] = attribute.group(2)
            continue
        prop = PROPERTY_DECLARATION.match(line)
        if prop and current is not None:
            kind, name = prop.group(1).strip().rstrip("?"), prop.group(2)
            if "JsonExtensionData" in attributes:
                current.open = True
            else:
                written = attributes.get("JsonProperty") or name[:1].lower() + name[1:]
                element = LIST_OF.fullmatch(kind)
                current.members[written.lower()] = (written, (element.group(1) if element else kind))
        if prop or line.strip() and not line.strip().startswith("//"):
            attributes = {}


def known_keys(classes, kind):
    """(keys as written, open) of a class and the classes it derives from."""
    keys, is_open = {}, False
    while kind in classes:
        info = classes[kind]
        for lower, member in info.members.items():
            keys.setdefault(lower, member)
        is_open = is_open or info.open
        kind = info.base
    return keys, is_open


def bind(value, kind, classes, where, strays):
    """A copy of `value` (a mapping, or a list of them) with the keys ConfIT matches without regard to case written
    the way the model spells them, so the checks below look a key up in one spelling. A key no property has goes into
    `strays` as (where, key, the keys the mapping knows); a key ConfIT reads with case, written in other case, stays
    as it was written, because ConfIT does not see it there."""
    if isinstance(value, list):
        return [bind(item, kind, classes, "%s[%d]" % (where, number), strays) for number, item in enumerate(value)]
    if not isinstance(value, dict) or classes is None or kind not in classes:
        return value
    members, is_open = known_keys(classes, kind)
    exact = READ_WITH_CASE.get(kind, ())
    bound = {}
    for key, item in value.items():
        member = members.get(key.lower()) if isinstance(key, str) else None
        if member is None:
            if not is_open and kind not in HEADER_RULES_CHECKED_SEPARATELY and isinstance(key, str) and not key.startswith("$"):
                strays.append((where, key, sorted(written for written, _ in members.values())))
            bound[key] = item
        elif member[0] in exact and key != member[0]:
            bound[key] = item
        else:
            bound[member[0]] = bind(item, member[1], classes, "%s.%s" % (where, member[0]) if where else member[0], strays)
    return bound


def stray_key_note(where, key, known):
    import difflib
    near = difflib.get_close_matches(key.lower(), [name.lower() for name in known], n=1, cutoff=0.6)
    hint = ("did you mean '%s'?" % next(name for name in known if name.lower() == near[0])
            if near else "it knows %s" % ", ".join(known))
    return "unknown key '%s' under %s — ConfIT does not read it (%s)" % (key, where or "the test", hint)


def custom_matchers(root):
    """The custom matcher names the project registers: every ["name"] = key in a C# file that mentions
    SemanticMatcherFunc or CustomMatchers. That covers the documented forms (a `customMatchers:` argument
    closed by `})`, `CustomMatchers = new() { ... }`, `config.CustomMatchers["name"] = ...`). A file that
    registers no matchers cannot whitelist a typo'd name."""
    found = set()
    key_re = re.compile(
        r'\["([A-Za-z][A-Za-z0-9_]*)"\]\s*=\s*(?:static\s+|new\s+SemanticMatcherFunc\s*|\(\s*SemanticMatcherFunc\s*\)\s*)?(?:\(|[A-Za-z_][\w.]*\s*[,;}\n)])'
        r'|\.Add\(\s*"([A-Za-z][A-Za-z0-9_]*)"\s*,'
        r'|\{\s*"([A-Za-z][A-Za-z0-9_]*)"\s*,\s*(?:static\s+)?(?:\(|[A-Za-z_])')
    for base, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ("bin", "obj", ".git")]
        for name in files:
            if not name.endswith(".cs"):
                continue
            try:
                text = read_text(os.path.join(base, name), errors="replace")
            except OSError:
                continue
            if "SemanticMatcherFunc" in text or "CustomMatchers" in text:
                for groups in key_re.findall(text):
                    found.update(name for name in groups if name)
    return found


def walk_strings(node):
    if isinstance(node, dict):
        for value in node.values():
            yield from walk_strings(value)
    elif isinstance(node, list):
        for value in node:
            yield from walk_strings(value)
    elif isinstance(node, str):
        yield node


def usually_has_body(status):
    """A 2xx other than 204 normally carries a body, so an omitted one is worth a second look."""
    try:
        code = int(status)
    except (TypeError, ValueError):
        return False
    return 200 <= code < 300 and code != 204


def blank(value):
    """Whether ConfIT's string.IsNullOrWhiteSpace holds for the value as the model reads it (a text)."""
    return value is None or not str(value).strip()


def check_method(path, name, where, method, report):
    """The method must be one RequestMethod.Parse knows, in any case (it upper-cases the text, and does not trim it)."""
    methods = request_methods()
    if "{{" in str(method):
        return                                  # filled in before the method is read
    if methods is not None and not blank(method) and str(method).upper() not in methods:
        report.error(path, name, "%s: '%s' is not supported; use %s" % (where, method, ", ".join(methods[:-1]) + " or " + methods[-1]))


def whole_milliseconds(value):
    return isinstance(value, int) and not isinstance(value, bool)


def check_pacing(path, name, api, request, report):
    """api.retry, api.delayBeforeMs / delayAfterMs and api.request.timeoutMs: whole numbers in range, the
    rules of ExecutionPlan.From (src/ConfIT/Runner/ExecutionPlan.cs), reported before the suite runs."""

    def check(key, value, minimum):
        if not whole_milliseconds(value):
            report.error(path, name, "%s must be a whole number, got '%s'" % (key, value))
        elif value < minimum:
            report.error(path, name, "%s must be %d or more, got %s" % (key, minimum, value))

    retry = api.get("retry")
    if retry is not None:
        if not isinstance(retry, dict):
            report.error(path, name, "api.retry must be a mapping with 'attempts' and 'intervalMs'")
        else:
            if "attempts" not in retry:
                report.error(path, name, "api.retry.attempts is required when api.retry is set")
            else:
                check("api.retry.attempts", retry["attempts"], 1)
            if "intervalMs" in retry:
                check("api.retry.intervalMs", retry["intervalMs"], 0)
    for key in ("delayBeforeMs", "delayAfterMs"):
        if key in api:
            check("api." + key, api[key], 0)
    if request.get("timeoutMs") is not None:
        check("api.request.timeoutMs", request["timeoutMs"], 1)


def check_mock_without_server(path, name, mock, suite_kind, report):
    """A `mock:` block in a suite that starts no mock server (an integration suite, or a component suite with no
    component.mock.url). ConfIT leaves the stubs alone there, as it always has: the test runs against the real
    dependency. It cannot leave a call check alone, because nothing would count the calls: `mock.strict: true` or any
    `verify` fails the test before its request (MockResponseRules.RejectCallChecksWithoutAServer)."""
    where = ("an integration suite" if suite_kind == "integration"
             else "a suite whose suite.config.yaml sets no component.mock.url")
    interactions = mock.get("interactions") if isinstance(mock, dict) else None
    check = ("mock.strict" if isinstance(mock, dict) and mock.get("strict") is True
             else "verify" if isinstance(interactions, list)
             and any(isinstance(item, dict) and item.get("verify") is not None for item in interactions)
             else None)
    if check:
        report.error(path, name, "%s checks the calls the service makes, but %s runs no mock server to record them; "
                                 "ConfIT fails the test before its request. Remove it, or set component.mock.url" % (check, where))
    else:
        report.warn(path, name, "'mock:' block in %s: no mock server runs there, so ConfIT ignores the stubs and the "
                                "test calls the real dependency" % where)


def check_structure(path, name, case, suite_kind, mock_url, folders, strategy, root, report):
    api = case.get("api")
    if not isinstance(api, dict):
        report.error(path, name, "no 'api' section")
        return

    request = api.get("request")
    if not isinstance(request, dict):
        report.error(path, name, "api.request is missing")
    else:
        graphql = request.get("graphql")
        if graphql is not None:
            if not isinstance(graphql, dict):
                report.error(path, name, "api.request.graphql must be a mapping")
            elif not graphql.get("query") and not graphql.get("queryFromFile"):
                report.error(path, name, "graphql block sets neither 'query' nor 'queryFromFile'")
        elif blank(request.get("method")):
            report.error(path, name, "api.request.method is missing")
        check_method(path, name, "api.request.method", request.get("method"), report)
        if not request.get("path"):
            report.error(path, name, "api.request.path is missing")

    check_pacing(path, name, api, request if isinstance(request, dict) else {}, report)

    response = api.get("response")
    if not isinstance(response, dict):
        report.error(path, name, "api.response is missing")
        return
    status = response.get("statusCode")
    if status is None:
        report.error(path, name, "api.response.statusCode is missing")
    elif usually_has_body(status) and not any(key in response for key in ("body", "bodyFromFile", "bodyText")):
        report.warn(
            path, name,
            "api.response has no 'body' — an omitted body expects an EMPTY response, so this test "
            "fails when the %s response carries JSON. Use 'body: {}' when every field is claimed "
            "by a matcher (a text or XML response whose assert or semantic states the text is the "
            "exception)." % status)

    if "bodyText" in response and not isinstance(response["bodyText"], str):
        report.warn(path, name, "api.response.bodyText is not text: ConfIT reads the value as written (42 is '42') but "
                                "YAML may have changed its spelling (1.50 is 1.5) — quote it")
    for mock_only in ("delayMs", "fault", "contentType"):
        if mock_only in response:
            report.error(path, name, "api.response.%s applies to mock responses only; remove it from the test's own "
                                     "expectation" % mock_only)

    mock = case.get("mock")
    if mock is not None and (suite_kind == "integration" or (suite_kind == "component" and not mock_url)):
        check_mock_without_server(path, name, mock, suite_kind, report)
    else:
        check_mock(path, name, mock, report)

    if strategy == "tags" and not case.get("tags") and not case.get("$teardown") and not case.get("$hook"):
        report.warn(path, name, "no 'tags:' — this test is skipped whenever the tag filter is active")

    check_fixture_files(path, name, case, folders, root, report)


# The fault names are read from the library for the same reason as the matcher and generator names.
FAULT_SOURCE = "src/ConfIT/Runner/Mock/MockFault.cs"


def mock_faults():
    """Names from MockFault's Kinds dictionary, or None when the source is unavailable."""
    names = library_names(FAULT_SOURCE)
    return set(names) if names else None


def check_mock_response(path, name, response, where, report):
    """One mock response (a stub's `response`, or an entry of `responses`): the rules of MockResponseRules.Validate
    (src/ConfIT/Runner/Mock/MockResponseRules.cs), reported before the suite runs."""
    if not isinstance(response, dict):
        return
    fault = response.get("fault")
    if fault is None and response.get("statusCode") is None:
        report.warn(path, name, "%s: a mock response has no 'statusCode' (and no 'fault'): ConfIT does not check it, "
                                "but the stub then answers 'HTTP/1.1 0', which an HTTP client refuses" % where)
    if "delayMs" in response and (not whole_milliseconds(response["delayMs"]) or response["delayMs"] < 0):
        report.error(path, name, "%s: delayMs must be a whole number, 0 or more, got '%s'" % (where, response["delayMs"]))
    if fault is not None:
        faults = mock_faults()
        if not isinstance(fault, str) or (faults is not None and fault.strip().lower() not in {f.lower() for f in faults}):
            report.error(path, name, "%s: fault '%s' is not supported; use %s (a connection reset is not offered)"
                         % (where, fault, " or ".join(sorted(faults)) if faults else "a supported fault"))
        if response.get("body") is not None or response.get("bodyText") is not None or response.get("bodyFromFile"):
            report.error(path, name, "%s: 'fault' cannot be combined with 'body' or 'bodyText'; a faulted call has no body" % where)
    if response.get("bodyText") is not None and not isinstance(response["bodyText"], str):
        report.warn(path, name, "%s: bodyText is not text: ConfIT reads the value as written (42 is '42') but YAML "
                                "may have changed its spelling (1.50 is 1.5) — quote it" % where)
    if response.get("bodyText") is not None and (response.get("body") is not None or response.get("bodyFromFile")):
        report.error(path, name, "%s: has both 'body' and 'bodyText'; a stub returns one body" % where)
    headers = response.get("headers")
    if (response.get("contentType") is not None and isinstance(headers, dict)
            and any(str(key).strip().lower() == "content-type" for key in headers)):
        report.error(path, name, "%s: has both 'contentType' and a Content-Type header; use one" % where)


def check_stub_request(path, name, where, interaction, report):
    """What a stub's request must say (MockInteractionRules.Validate): a method and a path, whether or not there is an
    answer; a method ConfIT cannot send only when there is one, because a stub with no response is left out. An
    interaction with no request at all is left out silently."""
    request = interaction.get("request")
    if not isinstance(request, dict):
        return
    graphql = isinstance(request.get("graphql"), dict)          # a graphql request without a method is a POST
    if blank(request.get("method")) and not graphql:
        report.error(path, name, "%s: request.method is missing; use GET, PUT, PATCH, POST or DELETE" % where)
    if blank(request.get("path")):
        report.error(path, name, "%s: request.path is missing; a stub matches a path" % where)
    answers = interaction.get("response") is not None or (isinstance(interaction.get("responses"), list)
                                                          and len(interaction["responses"]) > 0)
    if answers:
        check_method(path, name, where + ".request.method", request.get("method"), report)


def check_mock(path, name, mock, report):
    """mock.strict, and per interaction: one of response / responses and a well-formed verify — the rules of
    HttpMockServer.Initialize and CallChecker.Validate (src/ConfIT/Runner/Mock/), reported before the suite runs."""
    if not isinstance(mock, dict):
        return
    if "strict" in mock and not isinstance(mock["strict"], bool):
        report.error(path, name, "mock.strict must be true or false, got '%s'" % (mock["strict"],))

    for index, interaction in enumerate(mock.get("interactions") or []):
        if not isinstance(interaction, dict):
            continue
        where = "mock.interactions[%d]" % index
        has_response = interaction.get("response") is not None
        responses = interaction.get("responses")
        check_stub_request(path, name, where, interaction, report)
        if has_response and responses is not None:
            report.error(path, name, "%s has both 'response' and 'responses' — use one of them" % where)
        if has_response:
            check_mock_response(path, name, interaction["response"], where + ".response", report)
        if responses is not None:
            if not isinstance(responses, list) or not responses:
                report.error(path, name, "%s: 'responses' must be a list with at least one response" % where)
            else:
                for number, entry in enumerate(responses):
                    if not isinstance(entry, dict):
                        report.error(path, name, "%s: responses[%d] must be a mapping" % (where, number))
                    else:
                        check_mock_response(path, name, entry, "%s.responses[%d]" % (where, number), report)

        verify = interaction.get("verify")
        if verify is None:
            continue
        if not isinstance(verify, dict):
            report.error(path, name, "%s: 'verify' must be a mapping with 'count', or 'min' and/or 'max'" % where)
            continue
        if not has_response and responses is None:
            report.error(path, name, "%s: 'verify' needs a 'response' or 'responses' to count calls to" % where)
        counts = {key: verify.get(key) for key in ("count", "min", "max") if key in verify}
        if not counts:
            report.error(path, name, "%s: verify needs 'count', or 'min' and/or 'max'" % where)
        elif "count" in counts and len(counts) > 1:
            report.error(path, name, "%s: verify 'count' cannot be combined with 'min' or 'max'" % where)
        for key, value in counts.items():
            if not whole_milliseconds(value) or value < 0:
                report.error(path, name, "%s: verify.%s must be a whole number, 0 or more, got '%s'" % (where, key, value))
        if (whole_milliseconds(counts.get("min")) and whole_milliseconds(counts.get("max"))
                and counts["min"] > counts["max"]):
            report.error(path, name, "%s: verify.min (%s) is larger than verify.max (%s)"
                         % (where, counts["min"], counts["max"]))
        if "headers" in verify and not isinstance(verify["headers"], dict):
            report.error(path, name, "%s: verify.headers must be a mapping of header name to value" % where)


def check_fixture_files(path, name, case, folders, root, report):
    request_dir = folders.get("requestBody")
    response_dir = folders.get("responseBody")

    def exists(folder, filename):
        if not folder:
            return None
        return os.path.isfile(os.path.join(root, folder, filename))

    def check(payload, folder, label, key="bodyFromFile"):
        if not isinstance(payload, dict):
            return
        filename = payload.get(key)
        if not filename:
            return
        if not folder:
            report.error(path, name, "%s: '%s: %s' but suite.config.yaml sets no matching folders entry"
                         % (label, key, filename))
        elif exists(folder, filename) is False:
            report.error(path, name, "%s: '%s: %s' not found under %s/" % (label, key, filename, folder))

    api = case.get("api") or {}
    check(api.get("request"), request_dir, "api.request")
    check(api.get("response"), response_dir, "api.response")
    graphql = (api.get("request") or {}).get("graphql")
    if isinstance(graphql, dict):
        check(graphql, request_dir, "api.request.graphql", key="queryFromFile")
    for interaction in (case.get("mock") or {}).get("interactions") or []:
        if isinstance(interaction, dict):
            check(interaction.get("request"), request_dir, "mock.request")
            check(interaction.get("response"), response_dir, "mock.response")
            for entry in interaction.get("responses") or []:
                check(entry, response_dir, "mock.responses")


# The allowed values of matcher.mode and matcher.arrayOrder are the dictionaries in MatchSettings.cs, read here for
# the same reason as the generator and matcher names: a value added upstream never leaves this checker rejecting it.
MATCH_SETTINGS_SOURCE = "src/ConfIT/Matching/MatchSettings.cs"


def allowed_setting_values(dictionary):
    names = library_names(MATCH_SETTINGS_SOURCE, r'\["([A-Za-z]+)"\]', dictionary + r"\s*=\s*new[^{]*\{(.*?)\};")
    return [name.lower() for name in names] if names else None


def check_match_settings(path, name, matcher, report):
    for key, dictionary in (("mode", "Modes"), ("arrayOrder", "ArrayOrders")):
        if key not in matcher:
            continue
        allowed = allowed_setting_values(dictionary)
        value = matcher[key]
        if allowed is not None and (not isinstance(value, str) or value.strip().lower() not in allowed):
            report.error(path, name, "matcher.%s: '%s' is not one of [%s]" % (key, value, ", ".join(allowed)))


# The assertion operators are the dictionary in AssertionOperators.cs, read like the matcher and generator names.
ASSERT_OPERATORS_SOURCE = "src/ConfIT/Matching/AssertionOperators.cs"
ASSERT_PATH_ROOTS = ("$.body", "$.bodyText", "$.headers", "$.statusCode")
VARIABLE_ONLY = re.compile(r"^\{\{[^}]+\}\}$")


def assertion_operators():
    return library_names(ASSERT_OPERATORS_SOURCE, r'\["([A-Za-z]+)"\]\s*=', r"Operators\s*=\s*new\(\)\s*\{(.*?)\n    \};")


def check_assertions(path, name, assertions, report):
    """matcher.assert: a list of {path, each?, <operator>: <operand>...} entries."""
    if assertions is None:
        return
    if not isinstance(assertions, list):
        report.error(path, name, "matcher.assert must be a list of entries")
        return
    operators = assertion_operators()
    for index, entry in enumerate(assertions):
        where = "matcher.assert[%d]" % index
        if not isinstance(entry, dict):
            report.error(path, name, "%s must be a mapping with a 'path' and operators" % where)
            continue
        target = entry.get("path")
        only_exists = [key for key in entry if key not in ("path", "each")] == ["exists"]
        if not isinstance(target, str) or not target.startswith("$"):
            report.error(path, name, "%s.path must be a JSONPath starting with $ (got '%s')" % (where, target))
        elif target != "$" and not target.startswith(ASSERT_PATH_ROOTS) and not target.startswith("$.."):
            report.warn(path, name, "%s.path '%s' starts outside the response document — it holds only $.body, "
                                    "$.bodyText, $.headers and $.statusCode" % (where, target))
        elif ("[*]" in target or ".." in target or "?(" in target) and entry.get("each") is not True and not only_exists:
            report.warn(path, name, "%s: '%s' can select several values — when it does, the test fails unless "
                                    "'each: true' is set so every one is checked" % (where, target))
        if "each" in entry and not isinstance(entry["each"], bool):
            report.error(path, name, "%s.each must be true or false" % where)
        used = [key for key in entry if key not in ("path", "each")]
        if not used:
            report.error(path, name, "%s has no operator%s" % (where, " (valid: %s)" % ", ".join(operators) if operators else ""))
        for key in used:
            if operators is not None and key not in operators:
                report.error(path, name, "%s: '%s' is not an assertion operator (valid: %s)"
                             % (where, key, ", ".join(operators)))
                continue
            check_assertion_operand(path, name, "%s.%s" % (where, key), key, entry[key], report)


def check_assertion_operand(path, name, where, operator, operand, report):
    if isinstance(operand, str) and VARIABLE_ONLY.match(operand):
        return                                                  # a variable: its type is known only at run time
    numeric = isinstance(operand, (int, float)) and not isinstance(operand, bool)
    if operator in ("gt", "gte", "lt", "lte") and not numeric:
        report.error(path, name, "%s takes a number (got %r)" % (where, operand))
    elif operator == "count" and not (isinstance(operand, int) and not isinstance(operand, bool) and operand >= 0):
        report.error(path, name, "%s takes a whole number of zero or more (got %r)" % (where, operand))
    elif operator == "exists" and not isinstance(operand, bool):
        report.error(path, name, "%s takes true or false (got %r)" % (where, operand))
    elif operator == "in" and not isinstance(operand, list):
        report.error(path, name, "%s takes a list (got %r)" % (where, operand))
    elif operator in ("startsWith", "endsWith") and not isinstance(operand, str):
        report.error(path, name, "%s takes text (got %r) — quote it" % (where, operand))
    elif operator == "matches":
        regex_problem(path, name, report, where, operand)


def check_header_rules(path, name, headers, known, report):
    """matcher.headers: header name -> regular expression (pattern) or matcher spec (semantic)."""
    if headers is None:
        return
    if not isinstance(headers, dict):
        report.error(path, name, "matcher.headers must be a mapping with 'pattern' and/or 'semantic'")
        return

    for key in headers:
        if key not in ("pattern", "semantic"):
            report.error(path, name, "matcher.headers.%s is not a header rule — use 'pattern' or 'semantic' "
                                     "(operators on headers belong to matcher.assert)" % key)

    for header, regex in (headers.get("pattern") or {}).items():
        regex_problem(path, name, report, "matcher.headers.pattern['%s']" % header, regex)

    for header, spec in (headers.get("semantic") or {}).items():
        if not isinstance(spec, str):
            report.error(path, name, "matcher.headers.semantic['%s'] must be a matcher name" % header)
            continue
        if "(" in spec and not spec.endswith(")"):
            report.error(path, name, "matcher.headers.semantic['%s']: '%s' is missing its closing parenthesis"
                         % (header, spec))
            continue
        base = spec.split("(", 1)[0]
        if known is not None and base not in known:
            report.error(path, name, "matcher.headers.semantic['%s']: '%s' is not a built-in matcher and is not "
                                     "registered as a custom matcher in this project" % (header, base))


def check_response_headers(path, name, case, report):
    headers = ((case.get("api") or {}).get("response") or {}).get("headers")
    if headers is None:
        return
    if not isinstance(headers, dict):
        report.error(path, name, "api.response.headers must be a mapping of header names to values")
        return
    for header, value in headers.items():
        if value is not None and not isinstance(value, (str, bool, int, float)):
            report.error(path, name, "api.response.headers['%s'] must be a value, or ~ (null) to assert the header "
                                     "is absent" % header)


def check_matchers(path, name, case, known, report):
    matcher = (((case.get("api") or {}).get("response")) or {}).get("matcher")
    if not isinstance(matcher, dict):
        return

    semantic = matcher.get("semantic") or {}
    if isinstance(semantic, dict):
        for field, spec in semantic.items():
            if not isinstance(spec, str):
                report.error(path, name, "matcher.semantic['%s'] must be a matcher name" % field)
                continue
            if "(" in spec and not spec.endswith(")"):
                report.error(path, name, "matcher.semantic['%s']: '%s' is missing its closing parenthesis"
                             % (field, spec))
                continue
            base = spec.split("(", 1)[0]
            if known is not None and base not in known:
                report.error(path, name, "matcher.semantic['%s']: '%s' is not a built-in matcher and is not "
                                         "registered as a custom matcher in this project" % (field, base))
            if "*" in str(field):
                report.error(path, name, "matcher.semantic['%s']: wildcards are not supported by semantic "
                                         "matchers — use ignore or pattern for per-element fields" % field)
            elif any(seg.isdigit() for seg in str(field).split("__")):
                report.warn(path, name, "matcher.semantic['%s']: a digit segment is read as an object key (an array "
                                        "element is written items[0]); fine for a key such as errors__404" % field)

    check_header_rules(path, name, matcher.get("headers"), known, report)
    check_match_settings(path, name, matcher, report)
    check_assertions(path, name, matcher.get("assert"), report)

    patterns = matcher.get("pattern")
    for field, regex in (patterns.items() if isinstance(patterns, dict) else ()):
        regex_problem(path, name, report, "matcher.pattern['%s']" % field, regex)

    for kind in ("ignore", "pattern"):
        block = matcher.get(kind)
        paths = block if isinstance(block, list) else list(block) if isinstance(block, dict) else []
        for field in paths:
            if str(field).split("__")[-1] == "*":
                report.error(path, name, "matcher.%s['%s']: '*' cannot be the final segment — it selects an "
                                         "array to reach into, not the field being matched" % (kind, field))


def check_depends(path, cases, report):
    order = {name: i for i, (name, _) in enumerate(cases)}
    for index, (name, case) in enumerate(cases):
        depends = case.get("depends") or []
        if isinstance(depends, str):
            report.error(path, name, "depends must be a list: depends: [%s]" % depends)
            depends = [depends]
        for prerequisite in depends:
            if prerequisite not in order:
                report.error(path, name, "depends: '%s' — no test with that name in this file "
                                         "(depends is file-scoped)" % prerequisite)
            elif order[prerequisite] >= index:
                report.error(path, name, "depends: '%s' is defined later in the file — "
                                         "prerequisites must come first" % prerequisite)


def check_variables(files, report):
    extracted = {}          # short name -> [(position, test name)]
    declared = {}           # test name -> names declared in its `vars` block
    positions = {}          # test name -> position in run order
    generators = builtin_generators()

    for position, (path, name, case) in enumerate(flatten(files)):
        positions[name] = position
        block = ((case.get("api") or {}).get("response") or {}).get("extract") or {}
        if isinstance(block, dict):
            for variable in block:
                extracted.setdefault(variable, []).append((position, name))
        own = case.get("vars")
        if isinstance(own, dict):
            declared[name] = set(own)
            for variable in sorted(set(own) & set(block if isinstance(block, dict) else {})):
                report.error(path, name, "var '%s' is also extracted by this test — a name can only be "
                                         "defined once per test" % variable)
        elif own is not None:
            report.error(path, name, "'vars' must be a mapping of names to values")

    for position, (path, name, case) in enumerate(flatten(files)):
        mine = declared.get(name, set())
        seen = set()
        for text in walk_strings(case):
            for match in GEN_REF.finditer(text):
                reference = match.group(0)
                if reference in seen:
                    continue
                seen.add(reference)
                if generators is not None and match.group(2) not in generators:
                    report.error(path, name, "%s — unknown generator (supported: %s)"
                                 % (reference, ", ".join("$" + g for g in sorted(generators))))
            for match in VAR_REF.finditer(text):
                prefix, suffix = match.group(1), match.group(2)
                reference = match.group(0)
                if reference in seen:
                    continue
                seen.add(reference)
                if suffix:                                    # {{TestName.var}}
                    sources = [s for s in extracted.get(suffix, []) if s[1] == prefix]
                    is_var = suffix in declared.get(prefix, set())
                    if not sources and not is_var:
                        report.error(path, name, "%s — test '%s' neither extracts nor declares '%s'"
                                     % (reference, prefix, suffix))
                    elif prefix == name and is_var:
                        continue                              # a test's own var, evaluated before it runs
                    elif positions.get(prefix, position) >= position:
                        report.error(path, name, "%s is defined by a test that runs later" % reference)
                    continue
                if prefix in mine:                            # a test's own var wins over the store
                    continue
                sources = extracted.get(prefix, [])
                before = [s for s in sources if s[0] < position]     # only what has run by now can make a name ambiguous
                if not sources:
                    report.error(path, name, "%s is never extracted by any test" % reference)
                elif len(before) > 1:
                    report.error(path, name, "%s is extracted by %s — ambiguous; use {{TestName.%s}}"
                                 % (reference, " and ".join(s[1] for s in before), prefix))
                elif not before:
                    report.error(path, name, "%s is extracted by '%s', which runs later"
                                 % (reference, sources[0][1]))


def shared_names(first, second):
    """The variable names two tests of one name both store. VariableStore keeps extracted values and `vars` apart, so
    only `extract` with `extract` and `vars` with `vars` collide."""
    def keys(block):
        return set(block) if isinstance(block, dict) else set()

    def extract(case):
        return keys(((case.get("api") or {}).get("response") or {}).get("extract"))

    return sorted((extract(first) & extract(second)) | (keys(first.get("vars")) & keys(second.get("vars"))))


def check_duplicate_names(files, report):
    """A test name used in two files: ConfIT runs both. They share one result for `depends` and one set of
    variables, and the second fails with VariableCollisionException when both store a variable of the same name."""
    seen = {}
    for path, name, case in flatten(files):
        if name not in seen:
            seen[name] = (path, case)
            continue
        first_path, first_case = seen[name]
        shared = shared_names(first_case, case)
        if shared:
            report.error(path, name, "duplicate test name — also defined in %s, and both store '%s': the second fails "
                                     "with VariableCollisionException" % (os.path.basename(first_path), "', '".join(shared)))
        else:
            report.warn(path, name, "duplicate test name — also defined in %s: ConfIT runs both, and they share one "
                                    "result for 'depends' and one set of variables" % os.path.basename(first_path))


def flatten(files):
    for path, cases in files:
        for name, case in cases:
            yield path, name, case


# ----------------------------------------------------------------------------------- main


def main():
    root = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else ".")
    report = Report()
    SOURCE_PROBLEMS.clear()

    kind, mock_url, folders, strategy, config_path = read_suite(root, report)
    if kind is None and not any(item[1] == config_path for item in report.items):
        print("no suite.config.yaml with a 'component:' or 'integration:' section under %s — "
              "suite-level checks skipped" % root, file=sys.stderr)

    files = order_hooks(discover(root, report), config_path)
    if not files:
        print("no ConfIT test definition files found under %s" % root)
        if kind is not None and not getattr(report, "unreadable", 0):
            report.error(config_path, "", "suite.config.yaml declares a '%s:' section but no "
                                          "test definition files were found" % kind)
        return 1 if report.print(root) else 0

    known = builtin_matchers()
    if known is not None:
        known |= custom_matchers(root)

    for path, cases in files:
        for name, case in cases:
            check_structure(path, name, case, kind, mock_url, folders, strategy, root, report)
            check_matchers(path, name, case, known, report)
            check_response_headers(path, name, case, report)
        check_depends(path, cases, report)

    check_duplicate_names(files, report)
    check_variables(files, report)

    for source, problem in SOURCE_PROBLEMS.items():
        report.error(source, "", problem)

    print("checked %d test file(s), %d test(s)"
          % (len(files), sum(len(cases) for _, cases in files)))
    return 1 if report.print(root) else 0


if __name__ == "__main__":
    sys.exit(main())
