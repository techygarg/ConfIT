#!/usr/bin/env python3
"""Tests for check-docs.py: each rule is proven on a tiny repository built in a temp directory.

    python3 tools/test_check_docs.py
"""

import importlib.util
import os
import tempfile
import textwrap
import unittest

SPEC = importlib.util.spec_from_file_location("check_docs", os.path.join(os.path.dirname(os.path.abspath(__file__)), "check-docs.py"))
check_docs = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(check_docs)


REPOS = []
unittest.addModuleCleanup(lambda: [repo.dir.cleanup() for repo in REPOS])


class Repo:
    """A throwaway repository: write(path, text) then run(check)."""

    def __init__(self):
        self.dir = tempfile.TemporaryDirectory()
        self.root = self.dir.name
        REPOS.append(self)

    def write(self, rel, text):
        path = os.path.join(self.root, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(textwrap.dedent(text).lstrip("\n"))
        return self

    def gaps(self, *checks):
        return check_docs.run(self.root, set(checks) if checks else None)

    def messages(self, *checks, severity=None):
        return [g.message for g in self.gaps(*checks) if severity in (None, g.severity)]


MODEL = """
    public class TestApi
    {
        public int? DelayBeforeMs { get; set; }
        [JsonProperty("$teardown")]
        public bool Teardown { get; set; }
    }
    internal class Hidden
    {
        public string Secret { get; set; }
    }
"""


class SurfaceTests(unittest.TestCase):
    def test_undocumented_dsl_key_is_an_error(self):
        repo = Repo().write("src/ConfIT/Model/TestApi.cs", MODEL).write("doc/test-file-format.md", "# Format\n")
        self.assertTrue(any("delayBeforeMs" in m for m in repo.messages("surface", severity="error")))

    def test_documented_dsl_key_passes_and_internal_markers_are_ignored(self):
        repo = (Repo().write("src/ConfIT/Model/TestApi.cs", MODEL)
                .write("doc/test-file-format.md", "# Format\n\n```yaml\ndelayBeforeMs: 100\n```\n"))
        errors = repo.messages("surface", severity="error")
        self.assertEqual(errors, [])
        self.assertFalse(any("teardown" in m.lower() or "secret" in m.lower() for m in repo.messages("surface")))

    def test_key_only_in_prose_is_a_warning(self):
        repo = Repo().write("src/ConfIT/Model/TestApi.cs", MODEL).write("doc/test-file-format.md", "Use `delayBeforeMs` to pause.\n")
        self.assertTrue(any("only mentioned in prose" in m for m in repo.messages("surface", severity="warning")))

    def test_vocabulary_is_read_from_dictionaries_and_code_names_are_skipped(self):
        repo = (Repo().write("src/ConfIT/Variable/ValueGenerators.cs", '["name"] = 1;\n["uuid"] = 2;\n')
                .write("doc/variable-extraction-and-injection.md", "Generators: `{{$uuid}}`\n"))
        self.assertEqual(repo.messages("surface", severity="error"), [])
        repo.write("doc/variable-extraction-and-injection.md", "Nothing here\n")
        errors = repo.messages("surface", severity="error")
        self.assertTrue(any("`uuid`" in m for m in errors))
        self.assertFalse(any("`name`" in m for m in errors))

    def test_overridable_member_needs_a_backticked_mention(self):
        repo = Repo().write("src/ConfIT/BaseTest.cs", "protected virtual void Verify(int x) { }\n").write("doc/extending-confit.md", "Nothing.\n")
        self.assertTrue(any("Verify" in m for m in repo.messages("surface", severity="error")))
        repo.write("doc/extending-confit.md", "Override `BaseTest.Verify` to add checks.\n")
        self.assertEqual(repo.messages("surface", severity="error"), [])


    def test_an_overview_snippet_before_the_first_section_does_not_count_as_the_introducing_section(self):
        repo = (Repo().write("src/ConfIT/Model/TestApi.cs", MODEL)
                .write("doc/test-file-format.md", "# Format\n\n```yaml\ndelayBeforeMs: 1\n```\n\n## Pause\n\n```yaml\ndelayBeforeMs: 5\n```\n\n"
                       "📄 Live example: [x](../example/P/TestCase/01-a.yaml)\n"))
        self.assertFalse(any("no 'Live example'" in m for m in repo.messages("surface")))


class LinkTests(unittest.TestCase):
    def test_broken_file_and_anchor_are_errors_and_good_links_pass(self):
        repo = (Repo().write("doc/a.md", "# A\n\n[ok](./b.md#real-heading) [gone](./missing.md) [bad](./b.md#nope)\n")
                .write("doc/b.md", "# B\n\n## Real heading\n"))
        messages = repo.messages("links", severity="error")
        self.assertEqual(len(messages), 2)
        self.assertTrue(any("missing.md" in m for m in messages))
        self.assertTrue(any("#nope" in m for m in messages))

    def test_links_inside_code_fences_are_ignored(self):
        repo = Repo().write("doc/a.md", "# A\n\n```\n[x](./nothing.md)\n```\n")
        self.assertEqual(repo.messages("links"), [])


class EntryPointTests(unittest.TestCase):
    def test_page_missing_from_sidebar_and_readme_are_errors(self):
        repo = (Repo().write("doc/alpha.md", "# A\n").write("doc/beta.md", "# B\n")
                .write("website/sidebars.js", "items: ['alpha']\n").write("README.md", "[a](doc/alpha.md)\n"))
        messages = repo.messages("entry-points", severity="error")
        self.assertTrue(any("'beta' is not in the sidebar" in m for m in messages))
        self.assertTrue(any("'beta' is not linked from the README" in m for m in messages))
        self.assertFalse(any("'alpha'" in m for m in messages))

    def test_unpublished_pages_need_no_sidebar_entry(self):
        repo = Repo().write("doc/doc-strategy.md", "# S\n").write("website/sidebars.js", "items: []\n").write("README.md", "x\n")
        self.assertEqual(repo.messages("entry-points"), [])

    def test_skill_count_claim_must_match_and_unrelated_phrases_are_ignored(self):
        repo = (Repo().write("skills/one/SKILL.md", "x").write("skills/two/SKILL.md", "x").write("skills/three/SKILL.md", "x")
                .write("README.md", "Two agent skills live in the repository.\n")
                .write("doc/ai-skills.md", "## Why authoring is two skills\n"))
        messages = [m for m in repo.messages("entry-points", severity="error") if "skills but skills/" in m]
        self.assertEqual(len(messages), 1)
        self.assertIn("holds 3", messages[0])


class SkillFrontmatterTests(unittest.TestCase):
    def messages(self, frontmatter, folder="skills/alpha"):
        return Repo().write(folder + "/SKILL.md", "---\n%s\n---\n\n# Body\n" % frontmatter).messages("skill-frontmatter", severity="error")

    def test_plain_and_quoted_values_a_yaml_parser_accepts_pass(self):
        self.assertEqual(self.messages("name: alpha\ndescription: Use it when `integration:` appears, or \"quoted\" words."), [])
        self.assertEqual(self.messages("name: alpha\ndescription: 'Covers this: and that # too'"), [])

    def test_an_unquoted_colon_space_or_comment_sign_is_an_error_in_shipped_and_maintainer_skills(self):
        for folder in ("skills/alpha", ".claude/skills/alpha"):
            self.assertTrue(any("not valid YAML" in m for m in self.messages("name: alpha\ndescription: Black box: works from a spec", folder)))
        self.assertTrue(any("not valid YAML" in m for m in self.messages("name: alpha\ndescription: fix # later")))

    def test_a_missing_field_a_wrong_name_and_a_long_description_are_errors(self):
        self.assertTrue(any("no description" in m for m in self.messages("name: alpha")))
        self.assertTrue(any("differs from the folder" in m for m in self.messages("name: beta\ndescription: x")))
        self.assertTrue(any("1025 characters" in m for m in self.messages("name: alpha\ndescription: " + "a" * 1025)))
        self.assertEqual(self.messages("name: alpha\ndescription: " + "a" * 1024), [])

    def test_a_file_without_frontmatter_is_an_error(self):
        repo = Repo().write("skills/alpha/SKILL.md", "# No frontmatter\n")
        self.assertEqual(repo.messages("skill-frontmatter"), ["no frontmatter block"])


class SkillIndexTests(unittest.TestCase):
    def test_a_skill_without_the_reference_or_a_section_is_an_error_and_a_heading_clears_it(self):
        repo = Repo().write(".claude/skills/alpha-docs/SKILL.md", "x").write(".claude/skills/beta-examples/SKILL.md", "x")
        self.assertEqual(repo.messages("skill-index"), ["maintainer skills exist but .claude/skills/README.md does not"])
        repo.write(".claude/skills/README.md", "# Skills\n\n## alpha-docs\n\nbeta-examples is mentioned only in prose.\n")
        self.assertEqual(repo.messages("skill-index"), ["skill 'beta-examples' has no section"])
        repo.write(".claude/skills/README.md", "# Skills\n\n## alpha-docs\n\n### `beta-examples`\n")
        self.assertEqual(repo.messages("skill-index"), [])

    def test_a_longer_skill_name_does_not_satisfy_a_shorter_one(self):
        repo = Repo().write(".claude/skills/docs/SKILL.md", "x").write(".claude/skills/README.md", "## confit-docs-extra\n")
        self.assertEqual(repo.messages("skill-index"), ["skill 'docs' has no section"])

    def test_a_repository_without_maintainer_skills_needs_no_reference(self):
        self.assertEqual(Repo().write("README.md", "x\n").messages("skill-index"), [])


class ChangelogTests(unittest.TestCase):
    NOTE = "## [Unreleased]\n\n### Added\n\n- A feature.\n\n  **Compatibility:** `teardown` is now reserved.\n\n## [1.0.0]\n"

    def test_behaviour_note_without_an_upgrading_page_is_an_error(self):
        repo = Repo().write("CHANGELOG.md", self.NOTE)
        self.assertTrue(any("doc/upgrading.md does not exist" in m for m in repo.messages("changelog", severity="error")))

    def test_note_is_matched_by_its_identifiers(self):
        repo = Repo().write("CHANGELOG.md", self.NOTE).write("doc/upgrading.md", "# Upgrading\n")
        self.assertTrue(any("no entry for" in m for m in repo.messages("changelog", severity="warning")))
        repo.write("doc/upgrading.md", "# Upgrading\n\n## `teardown` is reserved\n")
        self.assertEqual(repo.messages("changelog"), [])

    def test_notes_in_released_sections_are_not_required(self):
        repo = Repo().write("CHANGELOG.md", "## [Unreleased]\n\n## [1.0.0]\n\n  **Compatibility:** old.\n")
        self.assertEqual(repo.messages("changelog"), [])


class ExampleTests(unittest.TestCase):
    def base(self):
        return (Repo().write("example/P/TestCase/05-array-responses.yaml", "# Array response matching — inline bodies.\nA:\n  api: {}\n")
                .write("example/P/Hooks/setup.yaml", "# Suite setup hook.\nS:\n  api: {}\n"))

    def test_unlinked_example_is_a_warning_and_a_link_clears_it(self):
        repo = self.base().write("doc/page.md", "# P\n")
        self.assertTrue(any("array-responses" in m for m in repo.messages("examples", severity="warning")))
        repo.write("doc/page.md", "[ex](../example/P/TestCase/05-array-responses.yaml)\n[hooks](../example/P/Hooks)\n")
        self.assertEqual(repo.messages("examples"), [])

    def test_related_capability_counts_as_linked(self):
        repo = (Repo().write("example/P/TestCase/13-teardown.yaml", "# Cleanup.\n").write("example/P/TestCase/16-teardown-and-hooks.yaml", "# Cleanup and hooks.\n")
                .write("doc/page.md", "[ex](../example/P/TestCase/16-teardown-and-hooks.yaml)\n"))
        self.assertEqual(repo.messages("examples"), [])

    def test_feature_map_describes_each_capability_with_its_pages(self):
        repo = self.base().write("doc/page.md", "[ex](../example/P/TestCase/05-array-responses.yaml)\n")
        entry = {e["topic"]: e for e in check_docs.feature_map(repo.root)}["array-responses"]
        self.assertEqual(entry["description"], "Array response matching — inline bodies.")
        self.assertEqual(entry["pages"], {"doc/page.md"})


    def test_demonstration_is_not_this_checks_job(self):
        repo = (self.base().write("src/ConfIT/Matching/AssertionOperators.cs", '["eq"] = 1;\n["endsWith"] = 2;\n')
                .write("doc/page.md", "[ex](../example/P/TestCase/05-array-responses.yaml)\n[hooks](../example/P/Hooks)\n"))
        self.assertEqual(repo.messages("examples"), [])      # example-coverage.py reports a name no example uses


class ManifestTests(unittest.TestCase):
    ENTRY = "teardown:\n  kind: behaviour\n  means: 'cleanup always runs'\n  where: [component]\n  marker: 'teardown'\n  doc: [filter.md, depends.md]\n  docmark: teardown\n"

    def repo(self):
        return Repo().write("tools/capabilities.yaml", self.ENTRY)

    def test_every_page_an_entry_names_must_exist_and_say_the_docmark(self):
        repo = self.repo().write("doc/filter.md", "Teardown steps ignore the filter.\n")
        messages = repo.messages("manifest", severity="error")
        self.assertEqual(len(messages), 1)
        self.assertIn("doc/depends.md does not exist", messages[0])
        repo.write("doc/depends.md", "A page about prerequisites only.\n")
        messages = repo.messages("manifest", severity="error")
        self.assertEqual(len(messages), 1)
        self.assertIn("never mentions 'teardown'", messages[0])
        repo.write("doc/depends.md", "A teardown step may depend on a test.\n")
        self.assertEqual(repo.messages("manifest"), [])

    def test_a_manifest_that_does_not_parse_is_an_error_here_too(self):
        repo = Repo().write("tools/capabilities.yaml", "broken:\n  kind: syntax\n  where: [component]\n  marker: 'x'\n")
        self.assertTrue(any("means is required" in m for m in repo.messages("manifest", severity="error")))

    def test_without_a_manifest_the_check_is_silent(self):
        self.assertEqual(Repo().write("doc/a.md", "x\n").messages("manifest"), [])


class StructureTests(unittest.TestCase):
    def test_long_pages_warn_and_unpublished_ones_do_not(self):
        long_text = "line\n" * (check_docs.PAGE_LENGTH_LIMIT + 5)
        repo = Repo().write("doc/long.md", long_text).write("doc/doc-strategy.md", long_text)
        messages = repo.messages("structure")
        self.assertEqual(len(messages), 1)
        self.assertIn("limit", messages[0])


class CommandLineTests(unittest.TestCase):
    def test_exit_code_follows_errors_only(self):
        warnings_only = Repo().write("doc/long.md", "line\n" * (check_docs.PAGE_LENGTH_LIMIT + 5))
        self.assertEqual(check_docs.main(["--root", warnings_only.root, "--only", "structure"]), 0)
        with_error = Repo().write("doc/a.md", "[x](./gone.md)\n")
        self.assertEqual(check_docs.main(["--root", with_error.root, "--only", "links"]), 1)


if __name__ == "__main__":
    unittest.main(verbosity=1)
