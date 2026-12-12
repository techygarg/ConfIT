#!/usr/bin/env python3
"""
example-coverage.py — which capabilities each example suite demonstrates, and where an example is missing.

The capabilities are the names found in src/ (every DSL key, config key, matcher, operator, generator and fault;
the same scan check-docs.py uses), so nothing here is a list kept by hand. A name is demonstrated in a suite when
it appears in the executable text of one of its tests, or in its suite.config.yaml. A name in a comment does not
count, and appearing is not proof: an example must also fail when its feature breaks, which the confit-examples
skill shows by breaking it.

Where an example must exist (CLAUDE.md, "Keeping Examples in Sync"):

  * a response, matcher, variable or lifecycle capability: the component AND the integration suite
  * a mock capability (stubs, `verify`, `strict`, faults, `responses`): the component AND the AppLauncher suite
    (integration has no mocks by design)
  * a command-mode startup key (`command`, `env`, `readiness`, ...): the AppLauncher suite
  * any other suite.config.yaml key: at least one suite

A capability without a name in src/ (a syntax such as `a__b`, a behaviour such as "teardown always runs") is not
seen here; the confit-examples skill judges those by reading the suites.

Usage:
    python3 .claude/skills/tools/example-coverage.py                  # the gaps and a one-line total
    python3 .claude/skills/tools/example-coverage.py --matrix         # every capability with the suites that show it
    python3 .claude/skills/tools/example-coverage.py --format json    # machine-readable
    python3 .claude/skills/tools/example-coverage.py --strict         # exit 1 when anything is a gap
"""

import argparse
import glob
import importlib.util
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))

SUITES = {
    "component": "User.ComponentTests",
    "integration": "User.IntegrationTests",
    "applauncher": "User.ComponentTests.AppLauncher",
}
SUITE_LETTER = {"component": "C", "integration": "I", "applauncher": "A"}

SKIP_KINDS = {"api-property", "contract-interface", "overridable-member", "exception", "msbuild-property", "env-var"}
MOCK_TYPES = {"TestMock", "MockInteraction", "CallVerification"}
MOCK_KEYS = {"mock", "delayMs", "fault", "contentType", "responses", "verify", "strict"}
STARTUP_KEYS = {"command", "stopCommand", "readiness", "env", "timeoutSeconds", "intervalMs", "port"}
BOTH_REGULAR = ("component", "integration")
BOTH_MOCK = ("component", "applauncher")

# The names the rules above judge wrongly, with the reason. Keep this short: an entry is an exception, not a list.
EXCEPTIONS = {
    # The mock types carry `headers` too, but it is first a request and response key.
    "headers": {"where": BOTH_REGULAR},
    "enableLogs": {"waive": "a logging switch: a passing example cannot assert console output, and a unit test pins the parsing"},
}


def load(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), os.path.join(HERE, name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


check_docs = load("check-docs")


#region The example suites

def read(path):
    with open(path, encoding="utf-8") as handle:
        return handle.read()


def strip_comments(text):
    """YAML text with full-line and trailing comments removed (a `#` inside quotes is kept)."""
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
            for name, parts in top_level_blocks(strip_comments(read(path))).items():
                units.extend({"name": name, "file": os.path.relpath(path, root), "text": part} for part in parts)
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


def evidence(index, suite, name):
    """The tests that use `name` as executable text, plus "suite.config.yaml" when the suite config does."""
    pattern = re.compile(r"(?<![A-Za-z0-9_])" + re.escape(name) + r"(?![A-Za-z0-9_])", re.M)
    found = sorted({u["name"] for u in index[suite]["units"] if pattern.search(u["text"])})
    return found + (["suite.config.yaml"] if pattern.search(index[suite]["config"]) else [])

#endregion


#region Judging

def required_suites(kind, name, owner_type):
    """The suites a name must be shown in, or ("any",) for at least one."""
    if name in EXCEPTIONS and "where" in EXCEPTIONS[name]:
        return EXCEPTIONS[name]["where"]
    if kind == "fault":
        return BOTH_MOCK
    if kind == "dsl-key":
        return BOTH_MOCK if owner_type in MOCK_TYPES or name in MOCK_KEYS else BOTH_REGULAR
    if kind == "config-key":
        return ("applauncher",) if name in STARTUP_KEYS else ("any",)
    return BOTH_REGULAR


def row_for(item, index):
    kind, name, source, owner_type = item
    required = required_suites(kind, name, owner_type)
    row = {"id": name, "kind": kind, "source": source, "required": list(required), "found": {}, "missing": [], "note": ""}
    if "waive" in EXCEPTIONS.get(name, {}):
        return dict(row, status="waived", note=EXCEPTIONS[name]["waive"])

    suites = SUITES if required == ("any",) else required
    row["found"] = {suite: evidence(index, suite, name) for suite in suites}
    shown = [suite for suite, names in row["found"].items() if names]
    row["missing"] = ([] if shown else ["any suite"]) if required == ("any",) else [s for s in required if s not in shown]
    return dict(row, status="gap" if row["missing"] else "ok")


def coverage(root):
    """(rows, errors): one row per capability, and an error for each exception that names nothing in src/."""
    items = [i for i in check_docs.surface(root) if i[0] not in SKIP_KINDS]
    names = {i[1] for i in items}
    errors = ["EXCEPTIONS['%s']: no such name in src/ (a stale exception; remove it)" % name for name in EXCEPTIONS if name not in names]
    index = example_index(root)
    return [row_for(item, index) for item in items], errors

#endregion


def main(argv=None):
    parser = argparse.ArgumentParser(description="Which capabilities each example suite demonstrates.")
    parser.add_argument("--root", default=REPO_ROOT)
    parser.add_argument("--format", choices=("text", "json"), default="text")
    parser.add_argument("--matrix", action="store_true", help="print every capability, not only the gaps")
    parser.add_argument("--strict", action="store_true", help="exit 1 when anything is a gap")
    args = parser.parse_args(argv)

    rows, errors = coverage(args.root)
    gaps = [r for r in rows if r["status"] == "gap"]
    if args.format == "json":
        print(json.dumps({"errors": errors, "capabilities": rows if args.matrix else [r for r in rows if r["status"] != "ok"]}, indent=2))
    else:
        for error in errors:
            print("  ERROR     " + error)
        if args.matrix:
            for r in sorted(rows, key=lambda r: (r["kind"], r["id"])):
                shown = "".join(SUITE_LETTER[s] if r["found"].get(s) else "." for s in SUITES)
                note = r["note"][:60] if r["status"] != "ok" else ""
                print("  %-3s %-8s %-18s %-30s needs %-22s %s" % (shown, r["status"], r["kind"], r["id"], "+".join(r["required"]), note))
        else:
            by_missing = {}
            for r in gaps:
                by_missing.setdefault(", ".join(r["missing"]), []).append(r)
            for missing, items in sorted(by_missing.items()):
                print("not demonstrated in: %s" % missing)
                for r in items:
                    print("  %-18s %-30s (%s)" % (r["kind"], r["id"], r["source"]))
        counts = {s: sum(1 for r in rows if r["status"] == s) for s in ("ok", "gap", "waived")}
        print("%d capabilities: %d demonstrated, %d gap(s), %d waived" % (len(rows), counts["ok"], counts["gap"], counts["waived"]))
    return 1 if errors or (args.strict and gaps) else 0


if __name__ == "__main__":
    sys.exit(main())
