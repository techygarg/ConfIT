#!/usr/bin/env python3
"""Tests for capabilities.py: the manifest parser, its validation, the example index and the verdict on an entry.

    python3 tools/test_capabilities.py
"""

import importlib.util
import os
import tempfile
import textwrap
import unittest

SPEC = importlib.util.spec_from_file_location("capabilities", os.path.join(os.path.dirname(os.path.abspath(__file__)), "capabilities.py"))
cap = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(cap)

REPOS = []
unittest.addModuleCleanup(lambda: [repo.cleanup() for repo in REPOS])


def repo_with(files):
    directory = tempfile.TemporaryDirectory()
    REPOS.append(directory)
    for relative, text in files.items():
        path = os.path.join(directory.name, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(textwrap.dedent(text).lstrip("\n"))
    return directory.name


class ParserTests(unittest.TestCase):
    def test_entries_scalars_lists_and_comments_are_read(self):
        entries, errors = cap.parse_manifest(textwrap.dedent("""
            # a comment

            path.nested:
              kind: syntax
              means: 'it''s one sentence: with a colon'
              where: [component, integration]
              marker: '(?m)^\\s+- \\w+'
              doc: [a.md, 'b, c.md']
            other:
              kind: derived
              waive: plain text
        """))
        self.assertEqual(errors, [])
        self.assertEqual(list(entries), ["path.nested", "other"])
        first = entries["path.nested"]
        self.assertEqual(first["means"], "it's one sentence: with a colon")
        self.assertEqual(first["where"], ["component", "integration"])
        self.assertEqual(first["marker"], r"(?m)^\s+- \w+")
        self.assertEqual(first["doc"], ["a.md", "b, c.md"])
        self.assertEqual(entries["other"]["waive"], "plain text")

    def test_a_repeated_id_or_field_a_nested_value_and_a_stray_line_are_errors(self):
        _, errors = cap.parse_manifest("a:\n  kind: syntax\n  kind: config\n  means:\nb:\nb:\nstray line\n")
        text = " ".join(errors)
        for expected in ("'kind' is given twice", "'means' has no value", "'b' is defined twice", "cannot read 'stray line'"):
            self.assertIn(expected, text)

    def test_comments_inside_quotes_survive_and_trailing_comments_are_dropped_by_strip_comments(self):
        text = "a: 1  # trailing\n  # full line\nb: '# kept'\nc: \"x # kept\"\n"
        self.assertEqual(cap.strip_comments(text), "a: 1\n\nb: '# kept'\nc: \"x # kept\"\n")


class ValidationTests(unittest.TestCase):
    def errors(self, text):
        entries, parse = cap.parse_manifest(textwrap.dedent(text))
        return parse + cap.validate(entries)

    GOOD = """
        x:
          kind: syntax
          means: 'a sentence'
          where: [component]
          marker: 'abc'
    """

    def test_a_complete_entry_has_no_errors(self):
        self.assertEqual(self.errors(self.GOOD), [])

    def test_each_rule_names_the_entry_and_the_problem(self):
        cases = {
            "kind: odd\n          means: m\n          where: [component]\n          marker: a": "kind must be one of",
            "kind: syntax\n          where: [component]\n          marker: a": "means is required",
            "kind: syntax\n          means: m\n          marker: a": "where must list the suites",
            "kind: syntax\n          means: m\n          where: [phone]\n          marker: a": "where lists 'phone'",
            "kind: syntax\n          means: m\n          where: [component]": "needs a marker or a config pattern",
            "kind: syntax\n          means: m\n          where: [component]\n          marker: '('": "not a valid pattern",
            "kind: syntax\n          means: m\n          where: [component]\n          marker: a\n          pending: p\n          waive: w": "pending or waive, not both",
            "kind: syntax\n          means: m\n          where: [component]\n          marker: a\n          docmark: d": "docmark needs doc",
            "kind: syntax\n          means: m\n          where: [component]\n          marker: a\n          colour: red": "unknown field 'colour'",
        }
        for body, message in cases.items():
            with self.subTest(message):
                entry = "x:\n" + "\n".join("  " + line.strip() for line in body.split("\n")) + "\n"
                self.assertTrue(any(message in e and e.startswith("x ") for e in self.errors(entry)), message)

    def test_pending_and_waive_replace_the_marker_and_a_derived_entry_takes_few_fields(self):
        self.assertEqual(self.errors("x:\n  kind: syntax\n  means: m\n  where: [component]\n  pending: later\n"), [])
        self.assertEqual(self.errors("isUrl:\n  kind: derived\n  where: [component]\n  waive: no\n"), [])
        self.assertTrue(any("unknown field 'marker'" in e for e in self.errors("isUrl:\n  kind: derived\n  marker: a\n  waive: no\n")))


class ExampleIndexTests(unittest.TestCase):
    ROOT = None

    @classmethod
    def setUpClass(cls):
        cls.ROOT = repo_with({
            "example/User.ComponentTests/TestCase/01-a.yaml": """
                # header mentions lte and isIsoDate
                CreateUser:
                  # lte only in a comment
                  tags:
                    - user
                  api:
                    request:
                      path: /api/user/{{id}}
                      method: GET   # inline comment with isUrl
                    response:
                      statusCode: 204
                Other:
                  api: {}
                teardown:
                  Cleanup:
                    api: {}
            """,
            "example/User.ComponentTests/TestCase/ref.json": '{"JsonTest": {"api": {"request": {"path": "/x"}}}}',
            "example/User.ComponentTests/suite.config.yaml": "component:\n  # enableLogs: true\n  redactHeaders: []\n",
            "example/User.IntegrationTests/TestCase/01-a.yaml": "Only:\n  api: {}\n",
            "example/User.ComponentTests.AppLauncher/Hooks/x.yaml": "setup:\n  Step:\n    api: {}\n",
        })
        cls.index = cap.example_index(cls.ROOT)

    def test_each_top_level_block_is_a_unit_with_its_file_and_comment_free_text(self):
        names = [u["name"] for u in self.index["component"]["units"]]
        self.assertEqual(sorted(names), ["CreateUser", "JsonTest", "Other", "teardown"])
        text = next(u["text"] for u in self.index["component"]["units"] if u["name"] == "CreateUser")
        self.assertIn("statusCode: 204", text)
        self.assertNotIn("lte", text)
        self.assertNotIn("isUrl", text)

    def test_json_tests_and_hook_blocks_are_units_too(self):
        self.assertTrue(any(u["name"] == "JsonTest" and '"api"' in u["text"] for u in self.index["component"]["units"]))
        self.assertEqual([u["name"] for u in self.index["applauncher"]["units"]], ["setup"])

    def test_a_marker_finds_tests_and_a_config_pattern_finds_the_suite_config(self):
        self.assertEqual(cap.find_evidence(self.index, "component", marker=r"statusCode:\s*204"), ["CreateUser"])
        self.assertEqual(cap.find_evidence(self.index, "component", config="redactHeaders"), ["suite.config.yaml"])
        self.assertEqual(cap.find_evidence(self.index, "integration", marker=r"statusCode:\s*204"), [])

    def test_a_name_in_a_comment_is_not_used_and_a_longer_word_does_not_count(self):
        self.assertFalse(cap.uses_name(self.index, "component", "lte"))
        self.assertFalse(cap.uses_name(self.index, "component", "enableLogs"))
        self.assertTrue(cap.uses_name(self.index, "component", "redactHeaders"))
        self.assertFalse(cap.uses_name(self.index, "component", "redact"))


class VerdictTests(unittest.TestCase):
    def setUp(self):
        self.index = ExampleIndexTests.index if ExampleIndexTests.ROOT else None

    def test_an_entry_is_ok_when_every_required_suite_shows_it_and_a_gap_names_the_others(self):
        entry = {"where": ["component", "integration"], "marker": r"statusCode:\s*204"}
        status, found, missing = cap.judge(entry, ExampleIndexTests.index)
        self.assertEqual((status, missing), ("gap", ["integration"]))
        self.assertEqual(found["component"], ["CreateUser"])
        self.assertEqual(cap.judge({"where": ["component"], "marker": "statusCode"}, ExampleIndexTests.index)[0], "ok")

    def test_pending_and_waived_are_never_gaps(self):
        self.assertEqual(cap.judge({"where": ["integration"], "pending": "later"}, ExampleIndexTests.index)[0], "pending")
        self.assertEqual(cap.judge({"where": ["integration"], "waive": "cannot"}, ExampleIndexTests.index)[0], "waived")


class ShippedManifestTests(unittest.TestCase):
    def test_the_manifest_in_this_repository_parses_and_validates(self):
        root = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
        entries, errors = cap.load_manifest(root)
        self.assertEqual(errors, [])
        self.assertGreater(len(entries), 10)


if __name__ == "__main__":
    unittest.main(verbosity=1)
