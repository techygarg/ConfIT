#!/usr/bin/env python3
"""Tests for check_boundary.py, each rule proven in a throwaway git repository."""

import importlib.util
import os
import subprocess
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location("check_boundary", os.path.join(os.path.dirname(os.path.abspath(__file__)), "check_boundary.py"))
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


class BoundaryTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = os.path.realpath(self.tmp.name)
        for args in (["init", "-q"], ["config", "user.email", "t@t"], ["config", "user.name", "t"]):
            subprocess.run(["git", *args], cwd=self.root, check=True, capture_output=True)
        self.write("doc/a.md", "a\n")
        self.write("src/ConfIT/X.cs", "class X {}\n")
        self.write("example/User.ComponentTests/User.ComponentTests.csproj", CSPROJ)
        self.write("example/User.ComponentTests/TestCase/01-a.yaml", "A:\n")
        self.commit("start")
        boundary.snapshot(self.root)

    def write(self, rel, text):
        path = os.path.join(self.root, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(text)

    def commit(self, message):
        subprocess.run(["git", "add", "-A"], cwd=self.root, check=True)
        subprocess.run(["git", "commit", "-q", "-m", message], cwd=self.root, check=True)

    def problems(self):
        return {rel: why for rel, why in boundary.check(self.root)}

    def test_documentation_and_example_changes_are_allowed(self):
        self.write("doc/a.md", "changed\n")
        self.write("doc/new-guide.md", "new\n")
        self.write("README.md", "r\n")
        self.write("example/User.ComponentTests/TestCase/02-b.yaml", "B:\n")
        self.write("example/User.IntegrationTests/suite.config.yaml", "integration:\n")
        self.write("website/sidebars.js", "x\n")
        self.assertEqual(self.problems(), {})

    def test_library_and_service_code_are_outside_the_boundary(self):
        self.write("src/ConfIT/X.cs", "class X { int y; }\n")
        self.write("example/User.Api/Controller/NewController.cs", "class C {}\n")
        self.write("test/ConfIT.UnitTest/NewTests.cs", "class T {}\n")
        self.write("tools/check-docs.py", "x\n")
        self.write("Makefile", "x\n")
        self.assertEqual(set(self.problems()), {"src/ConfIT/X.cs", "example/User.Api/Controller/NewController.cs",
                                                "test/ConfIT.UnitTest/NewTests.cs", "tools/check-docs.py", "Makefile"})

    def test_a_csharp_file_inside_an_example_test_project_is_outside_the_boundary(self):
        self.write("example/User.ComponentTests/UserComponentTests.cs", "class U {}\n")
        self.assertIn("example/User.ComponentTests/UserComponentTests.cs", self.problems())

    def test_registration_may_only_gain_none_update_lines(self):
        self.write("example/User.ComponentTests/User.ComponentTests.csproj", CSPROJ.replace(
            "  </ItemGroup>", '    <None Update="TestCase\\02-b.yaml">\n      <CopyToOutputDirectory>Always</CopyToOutputDirectory>\n    </None>\n  </ItemGroup>'))
        self.assertEqual(self.problems(), {})

    def test_registration_that_removes_or_edits_a_line_is_a_violation(self):
        self.write("example/User.ComponentTests/User.ComponentTests.csproj", CSPROJ.replace("<Project>", "<Project Sdk=\"x\">"))
        self.assertIn("example/User.ComponentTests/User.ComponentTests.csproj", self.problems())

    def test_registration_that_adds_another_kind_of_line_is_a_violation(self):
        self.write("example/User.ComponentTests/User.ComponentTests.csproj", CSPROJ.replace(
            "  </ItemGroup>", '    <PackageReference Include="Evil" />\n  </ItemGroup>'))
        self.assertIn("example/User.ComponentTests/User.ComponentTests.csproj", self.problems())

    def test_a_commit_is_a_violation(self):
        self.write("doc/a.md", "changed\n")
        self.commit("oops")
        self.assertIn("HEAD", self.problems())

    def test_changes_that_existed_before_the_snapshot_are_not_blamed_on_the_run(self):
        self.write("src/ConfIT/X.cs", "dirty before\n")
        boundary.snapshot(self.root)
        self.assertEqual(self.problems(), {})
        self.write("src/ConfIT/X.cs", "dirty before and during\n")
        self.assertIn("src/ConfIT/X.cs", self.problems())

    def test_deleting_a_library_file_is_a_violation(self):
        os.remove(os.path.join(self.root, "src/ConfIT/X.cs"))
        self.assertIn("src/ConfIT/X.cs", self.problems())


if __name__ == "__main__":
    unittest.main(verbosity=1)
