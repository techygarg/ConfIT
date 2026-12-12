#!/usr/bin/env python3
"""Tests for example-coverage.py: each rule is proven on a tiny repository built in a temp directory.

    python3 .claude/skills/tools/test_example_coverage.py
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


class ExceptionTests(unittest.TestCase):
    def test_a_waived_name_is_reported_and_never_a_gap(self):
        repo = Repo().write("src/ConfIT/Config/LoggingConfig.cs", "public class LoggingConfig\n{\n    public bool? EnableLogs { get; set; }\n}\n")
        self.assertEqual(repo.status("enableLogs"), "waived")

    def test_an_exception_naming_nothing_in_src_is_an_error(self):
        errors = Repo().rows()[1]
        self.assertTrue(any("EXCEPTIONS['enableLogs']: no such name in src/" in e for e in errors))


class CommandLineTests(unittest.TestCase):
    def test_strict_fails_only_for_a_gap(self):
        repo = Repo()
        repo.write("src/ConfIT/Config/LoggingConfig.cs", "public class LoggingConfig\n{\n    public bool? EnableLogs { get; set; }\n}\n")
        repo.write("src/ConfIT/Model/HttpTestResponse.cs", "public class HttpTestResponse\n{\n    public string? Headers { get; set; }\n}\n")
        self.assertEqual(repo.run(), 0)
        self.assertEqual(repo.run("--strict"), 1)

    def test_the_matrix_lists_every_capability_with_its_suites(self):
        repo = Repo().write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  x: isUrl\n")
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            coverage.main(["--root", repo.root, "--matrix"])
        line = next(l for l in out.getvalue().split("\n") if " isUrl " in l)
        self.assertTrue(line.strip().startswith("C.."))

    def test_the_real_repository_has_no_stale_exceptions(self):
        root = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
        self.assertEqual(coverage.coverage(root)[1], [])


if __name__ == "__main__":
    unittest.main(verbosity=1)
