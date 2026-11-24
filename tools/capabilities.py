#!/usr/bin/env python3
"""
capabilities.py — the capability manifest and the example index, shared by example-coverage.py and check-docs.py.

ConfIT promises three kinds of things. Names (a DSL key, a matcher, an operator, a fault) can be found by reading
src/, and the tools do that. But some promises have no name in the code: a syntax (`a__b` for a nested field), a
behaviour (teardown steps run whatever the filter says), a key whose name is too common to search for (`min`).
tools/capabilities.yaml lists those, and says where an example must show each one and which page must explain it.

An entry is a flat map; see the header of tools/capabilities.yaml for the fields. An entry is satisfied in a suite
when its `marker` matches the executable text (comments removed) of at least one test there, or its `config`
matches that suite's suite.config.yaml. Names found in src/ use the same rule with the name as the marker.

Only the Python standard library is used. The manifest is read by a small parser for the YAML subset it needs
(flat maps, single-line values, inline lists, full-line comments), because the tools cannot assume PyYAML.
"""

import glob
import json
import os
import re

SUITES = {
    "component": "User.ComponentTests",
    "integration": "User.IntegrationTests",
    "applauncher": "User.ComponentTests.AppLauncher",
}
MANIFEST = os.path.join("tools", "capabilities.yaml")
KINDS = ("syntax", "behaviour", "config", "derived")
FIELDS = {"kind", "means", "where", "marker", "config", "covers", "doc", "docmark", "pending", "waive"}
DERIVED_FIELDS = {"kind", "where", "pending", "waive"}


#region Reading files

def read(path):
    with open(path, encoding="utf-8") as handle:
        return handle.read()


def strip_comments(text):
    """YAML text with full-line and trailing comments removed (a `#` inside quotes is kept). Line count is preserved."""
    out = []
    for line in text.split("\n"):
        if re.match(r"\s*#", line):
            out.append("")
            continue
        for match in re.finditer(r"\s#", line):
            before = line[:match.start()]
            if before.count('"') % 2 == 0 and before.count("'") % 2 == 0:
                line = before.rstrip()
                break
        out.append(line)
    return "\n".join(out)

#endregion


#region The manifest

def parse_scalar(raw):
    raw = raw.strip()
    if len(raw) >= 2 and raw[0] == raw[-1] == "'":
        return raw[1:-1].replace("''", "'")
    if len(raw) >= 2 and raw[0] == raw[-1] == '"':
        return raw[1:-1].replace('\\"', '"')
    return raw


def parse_value(raw):
    raw = raw.strip()
    if raw.startswith("[") and raw.endswith("]"):
        inner = raw[1:-1].strip()
        return [parse_scalar(part) for part in re.split(r",(?=(?:[^']*'[^']*')*[^']*$)", inner)] if inner else []
    return parse_scalar(raw)


def parse_manifest(text):
    """(entries, errors): entries is {id: {field: value, "_line": n}} in file order."""
    entries, errors, current = {}, [], None
    for number, line in enumerate(text.split("\n"), 1):
        if not line.strip() or re.match(r"\s*#", line):
            continue
        head = re.match(r"^([A-Za-z0-9_.-]+):\s*$", line)
        field = re.match(r"^  ([a-z]+):\s*(.*)$", line)
        if head:
            if head.group(1) in entries:
                errors.append("line %d: '%s' is defined twice" % (number, head.group(1)))
            current = entries.setdefault(head.group(1), {"_line": number})
        elif field and current is not None:
            if not field.group(2).strip():
                errors.append("line %d: '%s' has no value (nested values are not supported)" % (number, field.group(1)))
            elif field.group(1) in current:
                errors.append("line %d: '%s' is given twice" % (number, field.group(1)))
            else:
                current[field.group(1)] = parse_value(field.group(2))
        else:
            errors.append("line %d: cannot read '%s' (an entry is `id:` then two-space `field: value` lines)" % (number, line.strip()[:60]))
    return entries, errors


def validate(entries):
    errors = []
    for ident, entry in entries.items():
        where = "%s (line %d)" % (ident, entry["_line"])
        kind = entry.get("kind")
        if kind not in KINDS:
            errors.append("%s: kind must be one of %s" % (where, ", ".join(KINDS)))
            continue
        allowed = DERIVED_FIELDS if kind == "derived" else FIELDS
        for key in entry:
            if key != "_line" and key not in allowed:
                errors.append("%s: unknown field '%s' for kind %s" % (where, key, kind))
        if "pending" in entry and "waive" in entry:
            errors.append("%s: give pending or waive, not both" % where)
        for suite in entry.get("where", []) if isinstance(entry.get("where", []), list) else ["?"]:
            if suite not in SUITES:
                errors.append("%s: where lists '%s'; the suites are %s" % (where, suite, ", ".join(SUITES)))
        if kind == "derived":
            continue
        if not entry.get("means"):
            errors.append("%s: means is required (one sentence a user can rely on)" % where)
        if not isinstance(entry.get("where"), list) or not entry["where"]:
            errors.append("%s: where must list the suites that must show it, e.g. [component, integration]" % where)
        if "pending" not in entry and "waive" not in entry and not (entry.get("marker") or entry.get("config")):
            errors.append("%s: needs a marker or a config pattern, or pending/waive with a reason" % where)
        for key in ("marker", "config"):
            if entry.get(key):
                try:
                    re.compile(entry[key])
                except re.error as exc:
                    errors.append("%s: %s is not a valid pattern (%s)" % (where, key, exc))
        if entry.get("docmark") and not entry.get("doc"):
            errors.append("%s: docmark needs doc" % where)
    return errors


def load_manifest(root):
    path = os.path.join(root, MANIFEST)
    if not os.path.isfile(path):
        return {}, []
    entries, errors = parse_manifest(read(path))
    return entries, errors + validate(entries)

#endregion


#region The example index

def top_level_blocks(text):
    """{name: [text, ...]} for each top-level key of a YAML test file."""
    blocks, name = {}, None
    for line in text.split("\n"):
        head = re.match(r"^([A-Za-z_][A-Za-z0-9_]*):", line)
        if head:
            name = head.group(1)
            blocks.setdefault(name, []).append([])
        if name is not None:
            blocks[name][-1].append(line)
    return {key: ["\n".join(lines) for lines in parts] for key, parts in blocks.items()}


def example_index(root):
    """{suite: {"units": [{name, file, text}], "config": text}}. A unit is a test (or a teardown or hook block) with comments removed."""
    index = {}
    for suite, folder in SUITES.items():
        base = os.path.join(root, "example", folder)
        units = []
        files = (glob.glob(os.path.join(base, "TestCase", "*.yaml")) + glob.glob(os.path.join(base, "TestCase", "*.yml"))
                 + glob.glob(os.path.join(base, "Hooks", "*.yaml")))
        for path in sorted(files):
            relative = os.path.relpath(path, root)
            for name, parts in top_level_blocks(strip_comments(read(path))).items():
                units.extend({"name": name, "file": relative, "text": part} for part in parts)
        for path in sorted(glob.glob(os.path.join(base, "TestCase", "*.json"))):
            try:
                data = json.loads(read(path))
            except ValueError:
                continue
            for name, value in (data.items() if isinstance(data, dict) else []):
                units.append({"name": name, "file": os.path.relpath(path, root), "text": json.dumps(value, indent=2)})
        config = os.path.join(base, "suite.config.yaml")
        index[suite] = {"units": units, "config": strip_comments(read(config)) if os.path.isfile(config) else ""}
    return index


def find_evidence(index, suite, marker=None, config=None):
    """Names of the tests whose text matches `marker`, plus "suite.config.yaml" when `config` matches it."""
    found = []
    if marker:
        pattern = re.compile(marker, re.M)
        found += sorted({u["name"] for u in index[suite]["units"] if pattern.search(u["text"])})
    if config and re.search(config, index[suite]["config"], re.M):
        found.append("suite.config.yaml")
    return found


def name_pattern(name):
    return r"(?<![A-Za-z0-9_])" + re.escape(name) + r"(?![A-Za-z0-9_])"


def uses_name(index, suite, name):
    """True when a test or the suite config uses `name` as executable text."""
    return bool(find_evidence(index, suite, marker=name_pattern(name), config=name_pattern(name)))

#endregion


#region Judging an entry

def judge(entry, index):
    """(status, found, missing): status is ok, gap, pending or waived; found maps suite -> evidence names."""
    if "waive" in entry:
        return "waived", {}, []
    if "pending" in entry:
        return "pending", {}, []
    found = {suite: find_evidence(index, suite, entry.get("marker"), entry.get("config")) for suite in entry.get("where", [])}
    missing = [suite for suite, names in found.items() if not names]
    return ("gap" if missing else "ok"), found, missing

#endregion
