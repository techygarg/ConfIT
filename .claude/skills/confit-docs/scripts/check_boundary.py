#!/usr/bin/env python3
"""
check_boundary.py — prove that a confit-docs run changed only what it is allowed to change.

The skill writes documentation, and, when a capability has no example (or an example is wrong), the
component and integration example files. It never changes library code. This script makes that rule
checkable instead of trusted:

    python3 check_boundary.py snapshot   # before the update phase: records the working tree
    python3 check_boundary.py check      # after it: exit 1 if anything outside the boundary changed

What may change
  * documentation       doc/**, README.md
  * website entry points  website/sidebars.js, website/src/components/HomepageFeatures/**
  * example files      example/<ComponentTests|IntegrationTests|ComponentTests.AppLauncher>/TestCase/**
                       (yaml, yml, json, graphql), example/User.IntegrationTests/Hooks/*.yaml, and each
                       example project's suite.config.yaml
  * registration       the component and AppLauncher .csproj: ONLY added <None Update> lines (the way a new
                       example file is copied to the output), nothing removed or edited
  * scratch            tmp/** (git-ignored)

Everything else is outside the boundary: src/, test/ (unit tests), tools/, the Makefile, CI, .lattice/,
CHANGELOG.md, CLAUDE.md, skills/, .claude/, example/User.Api, example/JustAnotherService, and any C# file.
A commit made during the run is also a violation: the skill leaves changes uncommitted.
"""

import difflib
import hashlib
import json
import os
import re
import subprocess
import sys

ALLOWED = [
    r"^doc/.+",
    r"^README\.md$",
    r"^website/sidebars\.js$",
    r"^website/src/components/HomepageFeatures/.+",
    r"^example/User\.(ComponentTests|IntegrationTests|ComponentTests\.AppLauncher)/TestCase/.+\.(yaml|yml|json|graphql)$",
    r"^example/User\.IntegrationTests/Hooks/[^/]+\.yaml$",
    r"^example/User\.(ComponentTests|IntegrationTests|ComponentTests\.AppLauncher)/suite\.config\.yaml$",
    r"^tmp/.+",
]
REGISTRATION = re.compile(r"^example/User\.(ComponentTests|ComponentTests\.AppLauncher)/[^/]+\.csproj$")
REGISTRATION_LINE = re.compile(r'^\s*(<None Update="TestCase[\\/][^"]+">|<CopyToOutputDirectory>Always</CopyToOutputDirectory>|</None>)\s*$')
SNAPSHOT = os.path.join("tmp", "docs-audit", "boundary-snapshot.json")


def git(root, *args):
    return subprocess.run(["git", *args], cwd=root, capture_output=True, text=True, check=True).stdout


def repo_root(start="."):
    return git(start, "rev-parse", "--show-toplevel").strip()


def dirty_files(root):
    """Files that differ from HEAD: modified, deleted or untracked (not ignored). {path: sha1 or None}."""
    out = {}
    for flag in ("-m", "-o", "-d"):
        for path in git(root, "ls-files", flag, "--exclude-standard").split("\n"):
            if path:
                full = os.path.join(root, path)
                out[path] = hashlib.sha1(open(full, "rb").read()).hexdigest() if os.path.isfile(full) else None
    return out


def snapshot(root):
    files = dirty_files(root)
    texts = {p: open(os.path.join(root, p), encoding="utf-8").read()
             for p in list(files) + git(root, "ls-files").split("\n")
             if p and REGISTRATION.match(p) and os.path.isfile(os.path.join(root, p))}
    data = {"head": git(root, "rev-parse", "HEAD").strip(), "files": files, "texts": texts}
    path = os.path.join(root, SNAPSHOT)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(data, handle)
    return data


def allowed(path):
    return any(re.match(pattern, path) for pattern in ALLOWED)


def registration_problem(root, path, before):
    """A registration file may only gain <None Update> lines."""
    now = open(os.path.join(root, path), encoding="utf-8").read().split("\n")
    old = before.split("\n")
    removed = [l for l in difflib.ndiff(old, now) if l.startswith("- ")]
    added = [l[2:] for l in difflib.ndiff(old, now) if l.startswith("+ ") and l[2:].strip()]
    if removed:
        return "a line was removed or edited (only added <None Update> lines are allowed): %s" % removed[0][2:].strip()
    bad = [l for l in added if not REGISTRATION_LINE.match(l)]
    return "a line other than a <None Update> registration was added: %s" % bad[0].strip() if bad else None


def check(root):
    path = os.path.join(root, SNAPSHOT)
    if not os.path.isfile(path):
        raise SystemExit("no snapshot: run `check_boundary.py snapshot` before the update phase")
    base = json.load(open(path, encoding="utf-8"))
    problems = []
    head = git(root, "rev-parse", "HEAD").strip()
    if head != base["head"]:
        problems.append(("HEAD", "a commit was made during the run; the skill leaves changes uncommitted"))
    now = dirty_files(root)
    for rel in sorted(set(now) | set(base["files"])):
        if now.get(rel, "clean") == base["files"].get(rel, "clean"):
            continue
        if REGISTRATION.match(rel) and rel in base["texts"]:
            problem = registration_problem(root, rel, base["texts"][rel])
            if problem:
                problems.append((rel, problem))
        elif not allowed(rel):
            problems.append((rel, "outside the boundary: the skill may not change this file"))
    return problems


def main(argv):
    if len(argv) != 2 or argv[1] not in ("snapshot", "check"):
        print(__doc__)
        return 2
    root = repo_root()
    if argv[1] == "snapshot":
        data = snapshot(root)
        print("snapshot of %d uncommitted file(s) at %s saved to %s" % (len(data["files"]), data["head"][:9], SNAPSHOT))
        return 0
    problems = check(root)
    for rel, why in problems:
        print("  OUTSIDE  %s: %s" % (rel, why))
    print("boundary: %s" % ("%d violation(s)" % len(problems) if problems else "ok, only documentation and example files changed"))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
