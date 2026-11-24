#!/usr/bin/env python3
"""
check-boundary.py — prove that a maintainer skill changed only what it is allowed to change.

A skill's write boundary is a rule, so it is checked, not trusted. Run `snapshot` before the skill edits
anything and `check` before it reports; `check` exits 1 when anything outside the profile changed, when a
file that may only grow lost or edited a line, or when a commit was made (skills leave changes uncommitted).

    python3 tools/check-boundary.py --profile docs snapshot
    python3 tools/check-boundary.py --profile docs check
    python3 tools/check-boundary.py --profile examples snapshot
    python3 tools/check-boundary.py --profile examples check [--allow-service]

Profiles
  docs      confit-docs: documentation only.
              free      doc/**, README.md, website/sidebars.js, website/src/components/HomepageFeatures/**,
                        tools/capabilities.yaml (the capability manifest: the doc and docmark of an entry)
  examples  confit-examples: the example suites and the capability manifest, and nothing else.
              additive  (new files and added lines only; an existing line may not be removed or edited)
                        example/<ComponentTests|IntegrationTests|ComponentTests.AppLauncher>/TestCase/**
                        example/User.IntegrationTests/Hooks/*.yaml, each example project's suite.config.yaml
              register  the component and AppLauncher .csproj: added <None Update> lines (and XML comments) only
              service   example/User.Api/Controller/**.cs, additive, and only with --allow-service (the
                        maintainer approved a sample-service change for this run)
              free      tools/capabilities.yaml (the marker, config, pending and waive of an entry)

Everything else is outside every profile: src/, test/ (unit tests), tools/, the Makefile, CI, .lattice/,
CLAUDE.md, CHANGELOG.md, skills/, .claude/, example/JustAnotherService, any other C# file.
tmp/** (git-ignored scratch) is always allowed.
"""

import argparse
import difflib
import hashlib
import json
import os
import re
import subprocess
import sys

EXAMPLE_PROJECTS = r"User\.(ComponentTests|IntegrationTests|ComponentTests\.AppLauncher)"
REGISTRATION_LINE = re.compile(r'^\s*(<None Update="TestCase[\\/][^"]+">|<CopyToOutputDirectory>Always</CopyToOutputDirectory>|</None>|<!--[^<>]*-->)\s*$')

# (kind, regex, extra) in priority order; kind is free | additive | register | service
PROFILES = {
    "docs": [
        ("free", r"^doc/.+", None),
        ("free", r"^README\.md$", None),
        ("free", r"^website/sidebars\.js$", None),
        ("free", r"^website/src/components/HomepageFeatures/.+", None),
        ("free", r"^tools/capabilities\.yaml$", None),
    ],
    "examples": [
        ("additive", r"^example/%s/TestCase/.+\.(yaml|yml|json|graphql)$" % EXAMPLE_PROJECTS, None),
        ("additive", r"^example/User\.IntegrationTests/Hooks/[^/]+\.yaml$", None),
        ("additive", r"^example/%s/suite\.config\.yaml$" % EXAMPLE_PROJECTS, None),
        ("register", r"^example/User\.(ComponentTests|ComponentTests\.AppLauncher)/[^/]+\.csproj$", REGISTRATION_LINE),
        ("service", r"^example/User\.Api/Controller/.+\.cs$", None),
        ("free", r"^tools/capabilities\.yaml$", None),
    ],
}
ALWAYS_FREE = r"^tmp/.+"
SNAPSHOT = os.path.join("tmp", "boundary-snapshot-%s.json")


def git(root, *args):
    return subprocess.run(["git", *args], cwd=root, capture_output=True, text=True, check=True).stdout


def repo_root(start="."):
    return git(start, "rev-parse", "--show-toplevel").strip()


def dirty_files(root):
    """Files that differ from HEAD: modified, deleted or untracked and not ignored. {path: sha1 or None}."""
    out = {}
    for flag in ("-m", "-o", "-d"):
        for path in git(root, "ls-files", flag, "--exclude-standard").split("\n"):
            if path:
                full = os.path.join(root, path)
                out[path] = hashlib.sha1(open(full, "rb").read()).hexdigest() if os.path.isfile(full) else None
    return out


def rule_for(profile, path, allow_service):
    if re.match(ALWAYS_FREE, path):
        return ("free", None)
    for kind, pattern, extra in PROFILES[profile]:
        if re.match(pattern, path):
            if kind == "service" and not allow_service:
                return None
            return (kind, extra)
    return None


def tracked_and_dirty(root):
    return sorted(set(git(root, "ls-files").split("\n")) | set(dirty_files(root)) - {""})


def snapshot(root, profile):
    files = dirty_files(root)
    texts = {}
    for path in tracked_and_dirty(root):
        rule = rule_for(profile, path, allow_service=True)
        if path and rule and rule[0] in ("additive", "register", "service") and os.path.isfile(os.path.join(root, path)):
            texts[path] = open(os.path.join(root, path), encoding="utf-8").read()
    data = {"profile": profile, "head": git(root, "rev-parse", "HEAD").strip(), "files": files, "texts": texts}
    path = os.path.join(root, SNAPSHOT % profile)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(data, handle)
    return data


def growth_problem(root, path, before, line_filter):
    """A file that may only grow: no line removed or edited; added lines must match `line_filter` when given."""
    now = open(os.path.join(root, path), encoding="utf-8").read().split("\n")
    old = before.split("\n")
    diff = list(difflib.ndiff(old, now))
    removed = [l for l in diff if l.startswith("- ")]
    if removed:
        return "an existing line was removed or edited (only additions are allowed): %s" % removed[0][2:].strip()[:100]
    if line_filter:
        bad = [l[2:] for l in diff if l.startswith("+ ") and l[2:].strip() and not line_filter.match(l[2:])]
        if bad:
            return "a line other than an allowed registration was added: %s" % bad[0].strip()[:100]
    return None


def check(root, profile, allow_service):
    path = os.path.join(root, SNAPSHOT % profile)
    if not os.path.isfile(path):
        raise SystemExit("no snapshot: run `check-boundary.py --profile %s snapshot` first" % profile)
    base = json.load(open(path, encoding="utf-8"))
    problems = []
    if git(root, "rev-parse", "HEAD").strip() != base["head"]:
        problems.append(("HEAD", "a commit was made during the run; skills leave changes uncommitted"))
    now = dirty_files(root)
    for rel in sorted(set(now) | set(base["files"])):
        if now.get(rel, "clean") == base["files"].get(rel, "clean"):
            continue
        rule = rule_for(profile, rel, allow_service)
        if rule is None:
            why = "outside the %s boundary" % profile
            if profile == "examples" and rule_for(profile, rel, True):
                why = "a sample-service change needs the maintainer's approval (run with --allow-service once approved)"
            problems.append((rel, why))
        elif rule[0] == "free":
            continue
        elif rel in base["texts"] and os.path.isfile(os.path.join(root, rel)):
            problem = growth_problem(root, rel, base["texts"][rel], rule[1])
            if problem:
                problems.append((rel, problem))
        elif rel in base["texts"]:
            problems.append((rel, "an existing example file was deleted"))
    return problems


def main(argv=None):
    parser = argparse.ArgumentParser(description="Check that a skill stayed inside its write boundary.")
    parser.add_argument("action", choices=("snapshot", "check"))
    parser.add_argument("--profile", required=True, choices=sorted(PROFILES))
    parser.add_argument("--allow-service", action="store_true", help="examples profile: the maintainer approved an additive sample-service change")
    args = parser.parse_args(argv)
    root = repo_root()
    if args.action == "snapshot":
        data = snapshot(root, args.profile)
        print("snapshot (%s): %d uncommitted file(s) at %s" % (args.profile, len(data["files"]), data["head"][:9]))
        return 0
    problems = check(root, args.profile, args.allow_service)
    for rel, why in problems:
        print("  OUTSIDE  %s: %s" % (rel, why))
    print("boundary (%s): %s" % (args.profile, "%d violation(s)" % len(problems) if problems else "ok"))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
