#!/usr/bin/env python3
"""Tests for check-boundary.py: each rule of each profile, proven in a throwaway git repository.

    python3 tools/test_check_boundary.py
"""

import importlib.util
import os
import subprocess
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location("check_boundary", os.path.join(os.path.dirname(os.path.abspath(__file__)), "check-boundary.py"))
boundary = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(boundary)

CSPROJ = """<Project>
  <ItemGroup>
    <None Update="TestCase\\01-a.yaml">
      <CopyToOutputDirectory>Always</CopyToOutputDirectory>
    </None>
  </ItemGroup>
</Project>
"""
CONTROLLER = "class C\n{\n    public int A() => 1;\n}\n"


class Base(unittest.TestCase):
    profile = None

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = os.path.realpath(self.tmp.name)
        for args in (["init", "-q"], ["config", "user.email", "t@t"], ["config", "user.name", "t"]):
            subprocess.run(["git", *args], cwd=self.root, check=True, capture_output=True)
        self.write("doc/a.md", "a\n")
        self.write("src/ConfIT/X.cs", "class X {}\n")
        self.write("example/User.ComponentTests/User.ComponentTests.csproj", CSPROJ)
        self.write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  api: {}\n")
        self.write("example/User.ComponentTests/suite.config.yaml", "component:\n")
        self.write("example/User.Api/Controller/ExamplesController.cs", CONTROLLER)
        self.commit("start")
        boundary.snapshot(self.root, self.profile)

    def write(self, rel, text):
        path = os.path.join(self.root, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(text)

    def commit(self, message):
        subprocess.run(["git", "add", "-A"], cwd=self.root, check=True)
        subprocess.run(["git", "commit", "-q", "-m", message], cwd=self.root, check=True)

    def problems(self, allow_service=False):
        return {rel: why for rel, why in boundary.check(self.root, self.profile, allow_service)}


class DocsProfileTests(Base):
    profile = "docs"

    def test_documentation_and_site_entry_points_are_free(self):
        self.write("tools/capabilities.yaml", "x:\n")
        self.write("doc/a.md", "changed\n")
        self.write("doc/new-guide.md", "new\n")
        self.write("README.md", "r\n")
        self.write("website/sidebars.js", "x\n")
        self.write("website/src/components/HomepageFeatures/index.js", "x\n")
        self.assertEqual(self.problems(), {})

    def test_examples_are_outside_the_docs_boundary(self):
        self.write("example/User.ComponentTests/TestCase/02-b.yaml", "B:\n")
        self.write("example/User.ComponentTests/suite.config.yaml", "component:\nredact: 1\n")
        self.assertEqual(set(self.problems()), {"example/User.ComponentTests/TestCase/02-b.yaml", "example/User.ComponentTests/suite.config.yaml"})

    def test_library_tools_and_service_code_are_outside(self):
        for rel in ("src/ConfIT/X.cs", "tools/x.py", "Makefile", "test/ConfIT.UnitTest/T.cs", "example/User.Api/Controller/Other.cs"):
            self.write(rel, "changed\n")
        self.assertEqual(len(self.problems()), 5)

    def test_a_commit_is_a_violation(self):
        self.write("doc/a.md", "changed\n")
        self.commit("oops")
        self.assertIn("HEAD", self.problems())

    def test_changes_that_existed_before_the_snapshot_are_not_blamed_on_the_run(self):
        self.write("src/ConfIT/X.cs", "dirty before\n")
        boundary.snapshot(self.root, self.profile)
        self.assertEqual(self.problems(), {})
        self.write("src/ConfIT/X.cs", "dirty before and during\n")
        self.assertIn("src/ConfIT/X.cs", self.problems())


class ExamplesProfileTests(Base):
    profile = "examples"

    def test_the_capability_manifest_may_be_edited_and_other_tools_may_not(self):
        self.write("tools/capabilities.yaml", "x:\n  kind: syntax\n")
        self.assertEqual(self.problems(), {})
        self.write("tools/check-docs.py", "changed\n")
        self.assertEqual(set(self.problems()), {"tools/check-docs.py"})

    def test_new_example_files_and_added_lines_are_allowed(self):
        self.write("example/User.ComponentTests/TestCase/02-b.yaml", "B:\n  api: {}\n")
        self.write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  api: {}\nC:\n  api: {}\n")
        self.write("example/User.ComponentTests/suite.config.yaml", "component:\n  redactHeaders: []\n")
        self.assertEqual(self.problems(), {})

    def test_an_existing_expectation_may_not_be_edited(self):
        self.write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n  api: {changed: 1}\n")
        self.assertIn("example/User.ComponentTests/TestCase/01-a.yaml", self.problems())

    def test_registration_may_only_gain_none_update_lines(self):
        csproj = "example/User.ComponentTests/User.ComponentTests.csproj"
        self.write(csproj, CSPROJ.replace("  </ItemGroup>", '    <None Update="TestCase\\02-b.yaml">\n      <CopyToOutputDirectory>Always</CopyToOutputDirectory>\n    </None>\n  </ItemGroup>'))
        self.assertEqual(self.problems(), {})
        self.write(csproj, CSPROJ.replace("  </ItemGroup>", '    <!-- Response body fixtures -->\n  </ItemGroup>'))
        self.assertEqual(self.problems(), {})                            # a comment is harmless
        self.write(csproj, CSPROJ.replace("  </ItemGroup>", '    <PackageReference Include="Evil" />\n  </ItemGroup>'))
        self.assertIn(csproj, self.problems())
        self.write(csproj, CSPROJ.replace("<Project>", '<Project Sdk="x">'))
        self.assertIn(csproj, self.problems())

    def test_the_sample_service_needs_the_flag_and_may_only_grow(self):
        controller = "example/User.Api/Controller/ExamplesController.cs"
        self.write(controller, "class C\n{\n    public int A() => 1;\n    public int B() => 2;\n}\n")   # a method added
        self.assertIn(controller, self.problems())                       # no flag: outside
        self.assertEqual(self.problems(allow_service=True), {})          # approved, purely additive
        self.write(controller, CONTROLLER.replace("=> 1", "=> 99"))
        self.assertIn(controller, self.problems(allow_service=True))     # an existing line changed

    def test_a_new_controller_needs_the_flag(self):
        self.write("example/User.Api/Controller/NewController.cs", "class N {}\n")
        self.assertIn("example/User.Api/Controller/NewController.cs", self.problems())
        self.assertEqual(self.problems(allow_service=True), {})

    def test_documentation_library_and_other_service_code_are_outside(self):
        for rel in ("doc/a.md", "src/ConfIT/X.cs", "example/User.Api/Operation/Handler.cs", "example/User.ComponentTests/UserComponentTests.cs"):
            self.write(rel, "changed\n")
        self.assertEqual(len(self.problems(allow_service=True)), 4)

    def test_deleting_an_existing_example_is_a_violation(self):
        os.remove(os.path.join(self.root, "example/User.ComponentTests/TestCase/01-a.yaml"))
        self.assertIn("example/User.ComponentTests/TestCase/01-a.yaml", self.problems())

    def test_a_commit_is_a_violation(self):
        self.write("example/User.ComponentTests/TestCase/02-b.yaml", "B:\n")
        self.commit("oops")
        self.assertIn("HEAD", self.problems())


if __name__ == "__main__":
    unittest.main(verbosity=1)
