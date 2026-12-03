#!/usr/bin/env python3
"""Tests for example-coverage.py: each rule is proven on a tiny repository built in a temp directory.

    python3 tools/test_example_coverage.py
"""

import contextlib
import importlib.util
import io
import os
import tempfile
import textwrap
import unittest

SPEC = importlib.util.spec_from_file_location("example_coverage", os.path.join(os.path.dirname(os.path.abspath(__file__)), "example-coverage.py"))
coverage = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(coverage)

REPOS = []
unittest.addModuleCleanup(lambda: [repo.cleanup() for repo in REPOS])

MATCHERS = '["isUrl"]  = 1;\n'
FAULT = '["emptyResponse"] = 1;\n'
STARTUP = "public class StartupConfig\n{\n    public Dictionary<string, string>? Env { get; set; }\n    public string? Settings { get; set; }\n}\n"
VERIFY = "public class CallVerification\n{\n    public int? Min { get; set; }\n    public int? Max { get; set; }\n}\n"


class Repo:
    def __init__(self):
        self.tmp = tempfile.TemporaryDirectory()
        REPOS.append(self.tmp)
        self.root = self.tmp.name
        (self.write("src/ConfIT/Matching/SemanticMatcher.cs", MATCHERS).write("src/ConfIT/Runner/Mock/MockFault.cs", FAULT)
         .write("src/ConfIT/Config/StartupConfig.cs", STARTUP).write("src/ConfIT/Model/CallVerification.cs", VERIFY))

    def write(self, rel, text):
        path = os.path.join(self.root, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(textwrap.dedent(text).lstrip("\n"))
        return self

    def rows(self):
        rows, errors = coverage.coverage(self.root)
        return {r["id"]: r for r in rows}, errors

    def status(self, name):
        return self.rows()[0][name]["status"]

    def missing(self, name):
        return self.rows()[0][name]["missing"]

    def manifest(self, text):
        return self.write("tools/capabilities.yaml", text)

    def run(self, *args):
        with contextlib.redirect_stdout(io.StringIO()):
            return coverage.main(["--root", self.root, *args])


class NameTests(unittest.TestCase):
    def test_a_name_no_suite_shows_is_missing_from_both_regular_suites(self):
        self.assertEqual(Repo().missing("isUrl"), ["component", "integration"])

    def test_a_name_in_a_comment_is_not_a_demonstration(self):
        repo = Repo().write("example/User.ComponentTests/TestCase/01-a.yaml", "# isUrl is mentioned here\nA:\n  # and here: isUrl\n  api: {}  # isUrl\n")
        self.assertEqual(repo.missing("isUrl"), ["component", "integration"])

    def test_a_name_in_executable_text_clears_that_suite_only(self):
        repo = Repo().write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  semantic:\n    x: isUrl\n")
        self.assertEqual(repo.missing("isUrl"), ["integration"])
        repo.write("example/User.IntegrationTests/TestCase/01-a.yaml", "A:\n  semantic:\n    x: isUrl\n")
        self.assertEqual(repo.status("isUrl"), "ok")

    def test_a_longer_word_is_not_the_name(self):
        repo = Repo().write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  x: isUrlish\n")
        self.assertEqual(repo.missing("isUrl"), ["component", "integration"])

    def test_a_fault_belongs_in_component_and_applauncher(self):
        repo = Repo().write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  fault: emptyResponse\n").write("example/User.IntegrationTests/TestCase/01-a.yaml", "A:\n  fault: emptyResponse\n")
        self.assertEqual(repo.missing("emptyResponse"), ["applauncher"])

    def test_a_command_mode_key_needs_the_applauncher_suite_and_another_config_key_any_suite(self):
        repo = Repo().write("example/User.ComponentTests/suite.config.yaml", "startup:\n  env:\n    A: b\n  settings: x\n")
        self.assertEqual(repo.missing("env"), ["applauncher"])
        self.assertEqual(repo.status("settings"), "ok")
        repo.write("example/User.ComponentTests.AppLauncher/suite.config.yaml", "startup:\n  env:\n    A: b\n")
        self.assertEqual(repo.status("env"), "ok")


class ManifestTests(unittest.TestCase):
    TEARDOWN = "teardown:\n  kind: behaviour\n  means: 'cleanup'\n  where: [component, integration]\n  marker: '(?m)^teardown:'\n"

    def test_an_entry_is_a_gap_in_each_suite_without_its_marker(self):
        repo = Repo().manifest(self.TEARDOWN).write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  api: {}\nteardown:\n  C:\n    api: {}\n")
        self.assertEqual(repo.rows()[0]["teardown"]["missing"], ["integration"])
        repo.write("example/User.IntegrationTests/TestCase/01-a.yaml", "teardown:\n  C:\n    api: {}\n")
        self.assertEqual(repo.status("teardown"), "ok")

    def test_a_marker_only_in_a_comment_is_not_evidence(self):
        repo = Repo().manifest(self.TEARDOWN).write("example/User.ComponentTests/TestCase/01-a.yaml", "# teardown:\nA:\n  api: {}\n")
        self.assertEqual(repo.rows()[0]["teardown"]["missing"], ["component", "integration"])

    def test_pending_and_waived_entries_are_reported_and_never_a_gap(self):
        repo = Repo().manifest("a:\n  kind: syntax\n  means: m\n  where: [component]\n  pending: not yet\nb:\n  kind: behaviour\n  means: m\n  where: [component]\n  waive: cannot pass\n")
        self.assertEqual((repo.status("a"), repo.status("b")), ("pending", "waived"))
        self.assertFalse({"a", "b"} & {i for i, r in repo.rows()[0].items() if r["status"] == "gap"})

    def test_covers_lets_an_entry_stand_for_generic_names_and_takes_its_status(self):
        repo = Repo().manifest("verify.range:\n  kind: syntax\n  means: m\n  where: [component, applauncher]\n  marker: '(?m)^\\s+(?:min|max):\\s*\\d'\n  covers: [min, max]\n")
        self.assertEqual(repo.rows()[0]["min"]["status"], "gap")
        for suite in ("User.ComponentTests", "User.ComponentTests.AppLauncher"):
            repo.write("example/%s/TestCase/01-a.yaml" % suite, "A:\n  verify:\n    min: 1\n")
        rows = repo.rows()[0]
        self.assertEqual((rows["verify.range"]["status"], rows["min"]["status"], rows["max"]["status"]), ("ok", "ok", "ok"))
        self.assertEqual(rows["min"]["note"], "covered by verify.range")


class ExceptionTests(unittest.TestCase):
    def test_a_derived_exception_can_waive_or_postpone_a_name_or_change_where_it_is_needed(self):
        repo = Repo().manifest("isUrl:\n  kind: derived\n  waive: nothing can assert it\nemptyResponse:\n  kind: derived\n  pending: needs a route\n")
        self.assertEqual((repo.status("isUrl"), repo.status("emptyResponse")), ("waived", "pending"))
        repo = Repo().manifest("isUrl:\n  kind: derived\n  where: [integration]\n").write("example/User.IntegrationTests/TestCase/01-a.yaml", "A:\n  x: isUrl\n")
        self.assertEqual(repo.status("isUrl"), "ok")

    def test_a_stale_exception_or_a_covers_that_names_nothing_is_an_error(self):
        repo = Repo().manifest("gone:\n  kind: derived\n  waive: x\nentry:\n  kind: syntax\n  means: m\n  where: [component]\n  pending: p\n  covers: [nothing]\n")
        errors = repo.rows()[1]
        self.assertTrue(any("gone: no such name in src/" in e for e in errors))
        self.assertTrue(any("covers 'nothing'" in e for e in errors))
        self.assertEqual(repo.run(), 1)


class CommandLineTests(unittest.TestCase):
    def test_strict_fails_only_for_a_gap_and_a_broken_manifest_always_fails(self):
        repo = Repo()
        self.assertEqual(repo.run(), 0)
        self.assertEqual(repo.run("--strict"), 1)
        broken = Repo().manifest("x:\n  kind: syntax\n")
        self.assertEqual(broken.run(), 1)

    def test_the_matrix_lists_every_capability_with_its_suites(self):
        repo = Repo().write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  x: isUrl\n")
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            coverage.main(["--root", repo.root, "--matrix"])
        line = next(l for l in out.getvalue().split("\n") if " isUrl " in l)
        self.assertTrue(line.strip().startswith("C.."))

    def test_the_real_repository_has_no_manifest_errors(self):
        root = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
        self.assertEqual(coverage.coverage(root)[1], [])


if __name__ == "__main__":
    unittest.main(verbosity=1)
