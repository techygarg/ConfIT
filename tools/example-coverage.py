#!/usr/bin/env python3
"""
example-coverage.py — which capabilities each example suite demonstrates, and where an example is missing.

The truth comes from two places, so nothing here is a list kept by hand:

  * names found in src/ (every DSL key, config key, matcher, operator, generator and fault; the same scan
    check-docs.py uses), judged by whether the name appears in the executable text of a suite's tests or its
    suite.config.yaml. A name that appears only in a comment does not count.
  * tools/capabilities.yaml, for what has no name in the code: a syntax, a behaviour, a key too common to
    search for. Each entry says where it must be shown and what the example must contain.

Where an example must exist (CLAUDE.md, "Keeping Examples in Sync"):

  * a response, matcher, variable or lifecycle capability: the component AND the integration suite
  * a mock capability (stubs, `verify`, `strict`, faults, `responses`): the component AND the AppLauncher suite
    (integration has no mocks by design)
  * a command-mode startup key (`command`, `env`, `readiness`, ...): the AppLauncher suite
  * any other suite.config.yaml key: at least one suite

A capability is OK, a gap (an example is missing), pending (a known gap with a reason in the manifest) or waived
(a passing example cannot show it; the reason is in the manifest). Pending and waived never fail the run; a
manifest that does not parse, a stale exception, or an entry pointing at nothing does.

Usage:
    python3 tools/example-coverage.py                  # the gaps, the pending list, a one-line total
    python3 tools/example-coverage.py --matrix         # every capability with the suites that show it
    python3 tools/example-coverage.py --format json    # machine-readable
    python3 tools/example-coverage.py --strict         # exit 1 when anything is a gap
"""

import argparse
import importlib.util
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))


def load(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), os.path.join(HERE, name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


check_docs = load("check-docs")
cap = load("capabilities")

SKIP_KINDS = {"api-property", "contract-interface", "overridable-member", "exception", "msbuild-property", "env-var"}
MOCK_TYPES = {"TestMock", "MockInteraction", "CallVerification"}
MOCK_KEYS = {"mock", "delayMs", "fault", "contentType", "responses", "verify", "strict"}
STARTUP_KEYS = {"command", "stopCommand", "readiness", "env", "timeoutSeconds", "intervalMs", "port"}
BOTH_REGULAR = ("component", "integration")
BOTH_MOCK = ("component", "applauncher")
SUITE_LETTER = {"component": "C", "integration": "I", "applauncher": "A"}


def required_suites(kind, name, owner_type):
    """The suites an item found in src/ must be shown in, or ("any",) for at least one."""
    if kind == "fault":
        return BOTH_MOCK
    if kind == "dsl-key":
        return BOTH_MOCK if owner_type in MOCK_TYPES or name in MOCK_KEYS else BOTH_REGULAR
    if kind == "config-key":
        return ("applauncher",) if name in STARTUP_KEYS else ("any",)
    return BOTH_REGULAR


def derived_row(item, index, entries, covered_by):
    kind, name, source, owner_type = item
    exception = entries.get(name) if entries.get(name, {}).get("kind") == "derived" else None
    required = tuple(exception["where"]) if exception and exception.get("where") else required_suites(kind, name, owner_type)
    row = {"id": name, "origin": "src", "kind": kind, "source": source, "required": list(required), "found": {}, "missing": [], "note": ""}
    if exception and "waive" in exception:
        return dict(row, status="waived", note=exception["waive"])
    if exception and "pending" in exception:
        return dict(row, status="pending", note=exception["pending"])
    if name in covered_by:
        return dict(row, status=covered_by[name]["status"], note="covered by " + covered_by[name]["id"], found=covered_by[name]["found"],
                    missing=covered_by[name]["missing"], required=covered_by[name]["required"])
    suites = cap.SUITES if required == ("any",) else required
    row["found"] = {s: cap.find_evidence(index, s, cap.name_pattern(name), cap.name_pattern(name)) for s in suites}
    shown = [s for s, names in row["found"].items() if names]
    row["missing"] = ([] if shown else ["any suite"]) if required == ("any",) else [s for s in required if s not in shown]
    return dict(row, status="gap" if row["missing"] else "ok")


def manifest_row(ident, entry, index):
    status, found, missing = cap.judge(entry, index)
    note = entry.get("pending") or entry.get("waive") or entry.get("means", "")
    return {"id": ident, "origin": "manifest", "kind": entry["kind"], "source": "tools/capabilities.yaml", "required": entry.get("where", []),
            "found": found, "missing": missing, "status": status, "note": note}


def coverage(root):
    """(rows, errors): one row per capability, and the problems with the manifest itself."""
    entries, errors = cap.load_manifest(root)
    index = cap.example_index(root)
    items = [i for i in check_docs.surface(root) if i[0] not in SKIP_KINDS]
    names = {i[1] for i in items}
    rows = [manifest_row(ident, e, index) for ident, e in entries.items() if e.get("kind") != "derived"]
    covered_by = {n: r for r in rows for e in [entries[r["id"]]] for n in e.get("covers", [])}
    for ident, entry in entries.items():
        if entry.get("kind") == "derived" and ident not in names:
            errors.append("%s: no such name in src/ (a stale exception; remove it)" % ident)
        for name in entry.get("covers", []):
            if name not in names:
                errors.append("%s: covers '%s', which is not a name in src/" % (ident, name))
    rows += [derived_row(i, index, entries, covered_by) for i in items]
    return rows, errors


def main(argv=None):
    parser = argparse.ArgumentParser(description="Which capabilities each example suite demonstrates.")
    parser.add_argument("--root", default=os.path.abspath(os.path.join(HERE, "..")))
    parser.add_argument("--format", choices=("text", "json"), default="text")
    parser.add_argument("--matrix", action="store_true", help="print every capability, not only the gaps")
    parser.add_argument("--strict", action="store_true", help="exit 1 when anything is a gap")
    args = parser.parse_args(argv)

    rows, errors = coverage(args.root)
    gaps = [r for r in rows if r["status"] == "gap"]
    pending = [r for r in rows if r["status"] == "pending"]
    if args.format == "json":
        print(json.dumps({"errors": errors, "capabilities": rows if args.matrix else [r for r in rows if r["status"] != "ok"]}, indent=2))
    else:
        for error in errors:
            print("  ERROR     " + error)
        if args.matrix:
            for r in sorted(rows, key=lambda r: (r["origin"], r["kind"], r["id"])):
                shown = "".join(SUITE_LETTER[s] if r["found"].get(s) else "." for s in cap.SUITES)
                need = "+".join(r["required"])
                print("  %-3s %-8s %-18s %-30s needs %-22s %s" % (shown, r["status"], r["kind"], r["id"], need, r["note"][:60] if r["status"] != "ok" else ""))
        else:
            by_missing = {}
            for r in gaps:
                by_missing.setdefault(", ".join(r["missing"]), []).append(r)
            for missing, items in sorted(by_missing.items()):
                print("not demonstrated in: %s" % missing)
                for r in items:
                    print("  %-18s %-30s (%s)" % (r["kind"], r["id"], r["source"]))
            if pending:
                print("pending (known, with a reason):")
                for r in pending:
                    print("  %-30s %s" % (r["id"], r["note"]))
        counts = {s: sum(1 for r in rows if r["status"] == s) for s in ("ok", "gap", "pending", "waived")}
        print("%d capabilities: %d demonstrated, %d gap(s), %d pending, %d waived" % (len(rows), counts["ok"], counts["gap"], counts["pending"], counts["waived"]))
    return 1 if errors or (args.strict and gaps) else 0


if __name__ == "__main__":
    sys.exit(main())
