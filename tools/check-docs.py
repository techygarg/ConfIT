#!/usr/bin/env python3
"""
check-docs.py — find documentation gaps that can be proven mechanically.

The ground truth is the source, never a hand-kept list: every DSL key, suite-config key, matcher,
assertion operator, value generator, fault name, MSBuild property, environment variable, extension
point and public exception is read from src/ConfIT/ and must be documented under doc/.

ERRORS (exit code 1) — provable gaps:

  * an item of the library's surface that no page mentions at all
  * a relative link or anchor in doc/ or README.md that does not resolve
  * a page missing from website/sidebars.js, or from the README documentation tables
  * a "N skills" claim that disagrees with the number of skills in skills/
  * a breaking or behaviour-change note in CHANGELOG.md [Unreleased] while doc/upgrading.md does not exist

WARNINGS — likely gaps, never fail the run:

  * a surface item mentioned only in prose (no code example anywhere)
  * a surface item that does not appear on the page that owns its kind
  * the section that introduces an item has no "Live example" link
  * a CHANGELOG note none of whose identifiers appear in doc/upgrading.md
  * a page longer than the length limit (one concept per page)
  * an example suite file that no page links (a capability CI proves works, but the docs never show)
  * a surface item that no example suite demonstrates (the repository requires one per DSL feature)

The example suites under example/ are the feature map: each file opens with a comment naming one
capability, CI proves it works, and the docs link to it as a "Live example". `--map` prints that map
(capability, files, the pages that link it) so a reader, or the skill, starts from what the library
demonstrably does and then checks the source for what the examples do not show.

Usage:
    python3 tools/check-docs.py [--root DIR] [--format text|json] [--only CHECK[,CHECK...]]

CHECK is one of: links, surface, entry-points, changelog, structure, examples.
`--map` prints the feature map built from the example suites and exits.
Judgement calls (is the explanation good? does a page belong in the right place? what is the owner
page of a new concept?) are not made here; they belong to the confit-docs skill, which runs this
script first and reasons about what it cannot see.
"""

import argparse
import glob
import importlib.util
import json
import os
import re
import sys

PAGE_LENGTH_LIMIT = 500        # lines; the strategy's "one concept per page" rule, made concrete
UNPUBLISHED = {"doc-strategy.md", "Package.Readme.md"}
NUMBER_WORDS = {"one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6}

# Names that are code, not vocabulary, even though they sit in a `["name"] =` dictionary.
VOCABULARY_SKIP = {"name"}

# kind -> the page that owns it (a mention elsewhere is allowed but not enough for a clean run).
OWNER = {
    "dsl-key": "test-file-format.md",              # refined by TYPE_OWNER / KEY_OWNER below
    "config-key": None,
    "api-property": "suite-setup.md",
    "msbuild-property": "suite-setup.md",
    "semantic-matcher": "matchers-and-patterns.md",
    "assertion-operator": "matchers-and-patterns.md",
    "match-setting": "matchers-and-patterns.md",
    "generator": "variable-extraction-and-injection.md",
    "fault": "mock-interactions.md",
    "contract-interface": "extending-confit.md",
    "overridable-member": "extending-confit.md",
    "exception": None,
    "env-var": None,
}

# A DSL key is owned by the page of the concept it belongs to, not always the generic format page.
TYPE_OWNER = {
    "Matcher": "matchers-and-patterns.md",
    "HeaderMatcher": "matchers-and-patterns.md",
    "AssertRule": "matchers-and-patterns.md",
    "TestMock": "mock-interactions.md",
    "MockInteraction": "mock-interactions.md",
    "CallVerification": "mock-interactions.md",
    "GraphqlRequest": "graphql-support.md",
}
KEY_OWNER = {"delayMs": "mock-interactions.md", "fault": "mock-interactions.md", "contentType": "mock-interactions.md"}

# Kinds whose documentation must include a code example somewhere. Vocabulary that a table row explains
# (a matcher, an operator, a generator) does not.
NEEDS_EXAMPLE = {"dsl-key", "config-key", "fault"}

# Words too common to say that a section "introduces" them: they appear in code of every kind.
GENERIC = {"path", "method", "body", "headers", "mode", "env", "query", "override", "matcher", "mock", "auth", "vars",
           "url", "name", "type", "token", "settings", "command", "interactions", "request", "response", "params",
           "tags", "depends", "api", "extract", "variables", "folders", "filter", "strategy", "scope", "count", "min", "max"}


class Gap:
    def __init__(self, check, severity, where, message, fix=""):
        self.check, self.severity, self.where, self.message, self.fix = check, severity, where, message, fix

    def as_dict(self):
        return {"check": self.check, "severity": self.severity, "where": self.where, "message": self.message, "fix": self.fix}


# ------------------------------------------------------------------------------------- reading


def read(path):
    with open(path, encoding="utf-8-sig") as handle:
        return handle.read()


def doc_pages(root):
    return sorted(glob.glob(os.path.join(root, "doc", "*.md")))


def camel(name):
    return name[:1].lower() + name[1:]


def strip_fences(text):
    """(prose, code) — the text outside fenced blocks and the text inside them."""
    prose, code, inside = [], [], False
    for line in text.split("\n"):
        if line.startswith("```"):
            inside = not inside
            continue
        (code if inside else prose).append(line)
    return "\n".join(prose), "\n".join(code)


def mentioned(term, text):
    return re.search(r"(?<![A-Za-z0-9_])" + re.escape(term) + r"(?![A-Za-z0-9_])", text) is not None


# ------------------------------------------------------------------------------ surface inventory

TYPE_DECL = re.compile(r"^\s*(public|internal)?\s*(?:sealed |abstract |static |partial |readonly )*(class|record|interface|enum|struct)\s+(\w+)")
PROPERTY = re.compile(r"^\s*public\s+(?:required\s+)?[\w<>\[\],\?\. ]+?\s+(\w+)\s*\{\s*get;")


def properties_of_public_types(path):
    """Yield (type, property, json_name_or_None) for public properties of public top-level types."""
    visible, current, previous = False, None, ""
    for line in read(path).split("\n"):
        decl = TYPE_DECL.match(line)
        if decl and not line.startswith("        "):          # top-level types only
            visible, current = decl.group(1) == "public", decl.group(3)
        prop = PROPERTY.match(line) if visible else None
        if prop:
            attr = re.search(r'\[JsonProperty\("([^"]+)"\)\]', previous)
            ignored = "[JsonIgnore]" in previous or "[JsonExtensionData]" in previous
            if not ignored:
                yield current, prop.group(1), attr.group(1) if attr else None
        if line.strip():
            previous = line


def dictionary_keys(path):
    return [k for k in re.findall(r'\["([A-Za-z][A-Za-z0-9_]*)"\]\s*=', read(path)) if k not in VOCABULARY_SKIP]


def surface(root):
    """The library's documentable surface: [(kind, name, source)]."""
    src, items = os.path.join(root, "src", "ConfIT"), []

    def add(kind, name, source, owner_type=None):
        if not any(i[0] == kind and i[1] == name for i in items):
            items.append((kind, name, os.path.relpath(source, root), owner_type))

    for folder, kind in (("Model", "dsl-key"), ("Config", "config-key")):
        for path in sorted(glob.glob(os.path.join(src, folder, "*.cs"))):
            for type_name, prop, json_name in properties_of_public_types(path):
                if json_name and json_name.startswith("$"):
                    continue
                if os.path.basename(path) == "SuiteConfig.cs":      # the C# property bag, written PascalCase in code
                    add("api-property", prop, path, type_name)
                else:
                    add(kind, json_name or camel(prop), path, type_name)

    for rel, kind in (
        ("Matching/SemanticMatcher.cs", "semantic-matcher"),
        ("Matching/AssertionOperators.cs", "assertion-operator"),
        ("Matching/MatchSettings.cs", "match-setting"),
        ("Variable/ValueGenerators.cs", "generator"),
        ("Runner/Mock/MockFault.cs", "fault"),
    ):
        path = os.path.join(src, rel)
        if os.path.isfile(path):
            for key in dictionary_keys(path):
                add(kind, key, path)

    for path in sorted(glob.glob(os.path.join(src, "Contract", "*.cs"))):
        for name in re.findall(r"public\s+interface\s+(\w+)", read(path)):
            add("contract-interface", name, path)

    base = os.path.join(src, "BaseTest.cs")
    if os.path.isfile(base):
        for name in re.findall(r"protected\s+virtual\s+[\w<>\[\]\?\. ]+?\s+(\w+)\s*\(", read(base)):
            add("overridable-member", name, base)

    for path in sorted(glob.glob(os.path.join(src, "**", "*.cs"), recursive=True)):
        text = read(path)
        for name in re.findall(r"public\s+(?:sealed\s+)?class\s+(\w+)\s*:\s*[\w.]*Exception\b", text):
            add("exception", name, path)
        for name in re.findall(r'"(CONFIT_[A-Z0-9_]+)"', text):
            add("env-var", name, path)

    targets = os.path.join(src, "build", "ConfIT.targets")
    if os.path.isfile(targets):
        for name in sorted(set(re.findall(r"<(ConfIT[A-Za-z]+)[ >]", read(targets)))):
            add("msbuild-property", name, targets)
    return items


# ------------------------------------------------------------------------------------- the checks


def slug(heading):
    text = re.sub(r"`", "", heading).strip().lower()
    return "".join(c for c in text if c.isalnum() or c in " -_").replace(" ", "-")


def anchors_of(path):
    return {slug(m.group(2)) for m in re.finditer(r"^(#{1,6})\s+(.*?)\s*$", read(path), re.M)}


def check_links(root):
    gaps, files = [], doc_pages(root) + [os.path.join(root, "README.md")]
    anchors = {f: anchors_of(f) for f in files if os.path.isfile(f)}
    for f in files:
        if not os.path.isfile(f):
            continue
        inside = False
        for number, line in enumerate(read(f).split("\n"), 1):
            if line.startswith("```"):
                inside = not inside
            if inside:
                continue
            for match in re.finditer(r"\]\(([^)\s]+)\)", line):
                target = match.group(1)
                if target.startswith(("http://", "https://", "mailto:")):
                    continue
                path, _, anchor = target.partition("#")
                resolved = os.path.normpath(os.path.join(os.path.dirname(f), path)) if path else f
                where = "%s:%d" % (os.path.relpath(f, root), number)
                if not os.path.exists(resolved):
                    gaps.append(Gap("links", "error", where, "link target does not exist: %s" % target, "fix the path or add the page"))
                elif anchor and resolved.endswith(".md") and resolved in anchors and anchor not in anchors[resolved]:
                    gaps.append(Gap("links", "error", where, "anchor does not exist: %s" % target, "rename the heading or fix the link"))
    return gaps


def section_of(text, term):
    """The H2 section (title, body) in which `term` first appears inside a fenced block, or None."""
    title, body, found, inside = "", [], None, False
    sections = []
    for line in text.split("\n"):
        if not inside and line.startswith("## "):
            sections.append((title, "\n".join(body)))
            title, body = line[3:].strip(), []
        else:
            body.append(line)
        if line.startswith("```"):
            inside = not inside
    sections.append((title, "\n".join(body)))
    for sec_title, sec_body in sections[1:]:           # the text before the first H2 is an overview, not the introducing section
        _, code = strip_fences(sec_body)
        if mentioned(term, code):
            return sec_title, sec_body
    return None


def owner_page(kind, name, owner_type):
    if kind == "dsl-key":
        return KEY_OWNER.get(name) or TYPE_OWNER.get(owner_type, OWNER["dsl-key"])
    return OWNER.get(kind)


def check_surface(root):
    gaps, pages = [], {os.path.basename(p): read(p) for p in doc_pages(root) if os.path.basename(p) not in UNPUBLISHED}
    readme = os.path.join(root, "README.md")
    everything = "\n".join(pages.values()) + ("\n" + read(readme) if os.path.isfile(readme) else "")
    _, code_all = strip_fences(everything)
    no_live = {}
    for kind, name, source, owner_type in surface(root):
        owner = owner_page(kind, name, owner_type)
        label = "`%s` (%s, from %s)" % (name, kind, source)
        if kind == "overridable-member":
            documented = re.search(r"`[^`]*\b%s\b[^`]*`" % re.escape(name), everything) is not None
            on_owner = re.search(r"`[^`]*\b%s\b[^`]*`" % re.escape(name), pages.get(owner, "")) is not None
        else:
            documented = mentioned(name, everything)
            on_owner = owner is None or mentioned(name, pages.get(owner, ""))
        if not documented:
            gaps.append(Gap("surface", "error", source, "%s is not documented anywhere" % label,
                            "document it%s" % (" in " + owner if owner else "")))
            continue
        if not on_owner:
            gaps.append(Gap("surface", "warning", source, "%s is documented, but not on %s" % (label, owner),
                            "describe it on %s too, or link to where it is described" % owner))
        if kind in NEEDS_EXAMPLE and not mentioned(name, code_all):
            gaps.append(Gap("surface", "warning", source, "%s is only mentioned in prose" % label, "show it in a code example"))
        elif (kind in NEEDS_EXAMPLE or kind in ("semantic-matcher", "assertion-operator", "generator", "match-setting")) \
                and name not in GENERIC and owner:
            located = section_of(pages.get(owner, ""), name)
            if located and "Live example" not in located[1]:
                no_live.setdefault((owner, located[0]), []).append(name)
    for (page_name, title), names in sorted(no_live.items()):
        gaps.append(Gap("surface", "warning", "doc/%s" % page_name,
                        "section '%s' introduces %s but has no 'Live example' link" % (title or "(top)", ", ".join("`%s`" % n for n in names[:6]) + (" …" if len(names) > 6 else "")),
                        "end the section with a link to a real file under example/"))
    return gaps


def check_entry_points(root):
    gaps = []
    stems = [os.path.basename(p)[:-3] for p in doc_pages(root) if os.path.basename(p) not in UNPUBLISHED]
    sidebar = os.path.join(root, "website", "sidebars.js")
    if os.path.isfile(sidebar):
        listed = set(re.findall(r"'([A-Za-z0-9._-]+)'", read(sidebar)))
        for stem in stems:
            if stem not in listed:
                gaps.append(Gap("entry-points", "error", "website/sidebars.js", "page '%s' is not in the sidebar" % stem, "add it to the matching category"))
    readme = os.path.join(root, "README.md")
    if os.path.isfile(readme):
        text = read(readme)
        for stem in stems:
            if "doc/%s.md" % stem not in text:
                gaps.append(Gap("entry-points", "error", "README.md", "page '%s' is not linked from the README documentation tables" % stem, "add a row to the matching table"))

    skills = len(glob.glob(os.path.join(root, "skills", "*", "SKILL.md")))
    for rel in ("README.md", os.path.join("doc", "Package.Readme.md"), os.path.join("doc", "ai-skills.md")):
        path = os.path.join(root, rel)
        if not os.path.isfile(path):
            continue
        for number, line in enumerate(read(path).split("\n"), 1):
            for match in re.finditer(r"\b(one|two|three|four|five|six|\d+)\s+(?:agent\s+)?skills\s+(?:live|ship|that|in|are bundled)\b", line, re.I):
                word = match.group(1).lower()
                claimed = NUMBER_WORDS.get(word) if word in NUMBER_WORDS else int(word)
                if claimed != skills:
                    gaps.append(Gap("entry-points", "error", "%s:%d" % (rel, number),
                                    "says %s skills but skills/ holds %d" % (match.group(1), skills), "correct the count"))
    return gaps


def changelog_notes(root):
    path = os.path.join(root, "CHANGELOG.md")
    if not os.path.isfile(path):
        return []
    text = read(path)
    start = text.find("## [Unreleased]")
    if start < 0:
        return []
    end = text.find("\n## [", start + 5)
    block = text[start: end if end > 0 else len(text)]
    notes = []
    for paragraph in re.split(r"\n\s*\n", block):
        stripped = paragraph.strip()
        if re.match(r"\*\*(Compatibility|Behaviou?r (change|note)|Breaking)", stripped):
            notes.append(stripped)
    return notes


def check_changelog(root):
    notes = changelog_notes(root)
    if not notes:
        return []
    upgrading = os.path.join(root, "doc", "upgrading.md")
    if not os.path.isfile(upgrading):
        return [Gap("changelog", "error", "CHANGELOG.md",
                    "%d breaking or behaviour-change notes in [Unreleased], and doc/upgrading.md does not exist" % len(notes),
                    "create doc/upgrading.md with one entry per note: what changed, who is affected, what to do")]
    text, gaps = read(upgrading), []
    for note in notes:
        tokens = [t for t in re.findall(r"`([^`]{3,})`", note)]
        if tokens and not any(t in text for t in tokens):
            gaps.append(Gap("changelog", "warning", "doc/upgrading.md",
                            "no entry for: %s" % re.sub(r"\s+", " ", note)[:110] + "…", "add an upgrade entry naming %s" % ", ".join("`%s`" % t for t in tokens[:3])))
    return gaps


def check_structure(root):
    gaps = []
    for path in doc_pages(root):
        name = os.path.basename(path)
        lines = len(read(path).split("\n"))
        if name not in UNPUBLISHED and lines > PAGE_LENGTH_LIMIT:
            gaps.append(Gap("structure", "warning", "doc/%s" % name, "%d lines (limit %d): more than one concept per page" % (lines, PAGE_LENGTH_LIMIT),
                            "move a self-contained section to its own page and link it"))
    return gaps


EXAMPLE_GLOBS = ("TestCase/*.yaml", "TestCase/*.yml", "TestCase/*.json", "Hooks/*.yaml")


def example_files(root):
    """Example suite files that demonstrate the DSL: [(path relative to root)]."""
    found = []
    for pattern in EXAMPLE_GLOBS:
        found += glob.glob(os.path.join(root, "example", "*", pattern))
    return sorted(os.path.relpath(f, root) for f in found)


def topic_of(rel):
    """`example/X/TestCase/13-teardown.yaml` -> `teardown`: the capability the file is named for."""
    return re.sub(r"^\d+-", "", os.path.splitext(os.path.basename(rel))[0])


def describe_example(root, rel):
    """The first sentence of the file's opening comment (up to the first full stop at the end of a line)."""
    lines = []
    for line in read(os.path.join(root, rel)).split("\n"):
        if not line.startswith("#"):
            if lines or line.strip():
                break
            continue
        text = line.lstrip("# ").strip()
        if not text and lines:
            break
        if text:
            lines.append(text)
        if text.endswith("."):
            break
    text = " ".join(lines)
    text = re.sub(r"^[A-Z]+-\d+:?\s*", "", text)               # a leading spec id such as "FLOW-002:"
    return (text or "(no header comment)")[:150]


def linked_examples(root):
    """{example file: [pages that link it]} from every doc page and the README."""
    links = {}
    pages = [p for p in doc_pages(root)] + [os.path.join(root, "README.md")]
    for page in pages:
        if not os.path.isfile(page):
            continue
        text = read(page)
        for match in re.finditer(r"example/([\w.]+)/((?:TestCase|Hooks)/[\w./-]+?\.(?:yaml|yml|json))", text):
            links.setdefault("example/%s/%s" % match.groups(), set()).add(os.path.relpath(page, root))
        for match in re.finditer(r"example/([\w.]+)/Hooks\b(?!/[\w.-]+\.yaml)", text):      # a link to the Hooks folder
            for hook in glob.glob(os.path.join(root, "example", match.group(1), "Hooks", "*.yaml")):
                links.setdefault(os.path.relpath(hook, root), set()).add(os.path.relpath(page, root))
    return links


def feature_map(root):
    """[{topic, files, description, pages}] — one entry per capability the example suites demonstrate."""
    linked, topics = linked_examples(root), {}
    for rel in example_files(root):
        if os.path.basename(rel).startswith("json-format-reference"):
            continue
        entry = topics.setdefault(topic_of(rel), {"topic": topic_of(rel), "files": [], "description": "", "pages": set()})
        entry["files"].append(rel)
        entry["description"] = entry["description"] or describe_example(root, rel)
        entry["pages"] |= linked.get(rel, set())
    # a file is covered when a page links any file of a related capability (teardown / teardown-and-hooks)
    for entry in topics.values():
        for other in topics.values():
            if entry is not other and (entry["topic"] in other["topic"] or other["topic"] in entry["topic"]):
                entry["pages"] |= other["pages"]
    return sorted(topics.values(), key=lambda e: e["files"][0].split("/")[-1])


def check_examples(root):
    gaps = []
    for entry in feature_map(root):
        if not entry["pages"]:
            gaps.append(Gap("examples", "warning", entry["files"][0],
                            "capability '%s' is demonstrated by the example suites but no page links it: %s" % (entry["topic"], entry["description"]),
                            "link %s from the page that owns it, as a 'Live example'" % os.path.basename(entry["files"][0])))
    return gaps


def load_capabilities():
    spec = importlib.util.spec_from_file_location("capabilities", os.path.join(os.path.dirname(os.path.abspath(__file__)), "capabilities.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def check_manifest(root):
    """Each capability in tools/capabilities.yaml that names a page must be explained there (the page exists and says the docmark)."""
    cap = load_capabilities()
    entries, problems = cap.load_manifest(root)
    gaps = [Gap("manifest", "error", cap.MANIFEST, problem, "fix the entry (the header of the file lists the fields)") for problem in problems]
    for ident, entry in entries.items():
        pages = entry.get("doc", [])
        for page in [pages] if isinstance(pages, str) else pages:
            path = os.path.join(root, "doc", page)
            if not os.path.isfile(path):
                gaps.append(Gap("manifest", "error", cap.MANIFEST, "%s: doc/%s does not exist" % (ident, page), "name the page that owns it"))
            elif entry.get("docmark") and entry["docmark"].lower() not in read(path).lower():
                gaps.append(Gap("manifest", "error", "doc/" + page, "'%s' is not explained: the page never mentions '%s'" % (ident, entry["docmark"]),
                                "add a sentence or a section for it: %s" % entry.get("means", "")))
    return gaps


def check_skill_index(root):
    """Every maintainer skill under .claude/skills/ needs its own section in .claude/skills/README.md."""
    names = sorted(os.path.basename(os.path.dirname(p)) for p in glob.glob(os.path.join(root, ".claude", "skills", "*", "SKILL.md")))
    if not names:
        return []
    index = os.path.join(root, ".claude", "skills", "README.md")
    if not os.path.isfile(index):
        return [Gap("skill-index", "error", ".claude/skills", "maintainer skills exist but .claude/skills/README.md does not",
                    "write the reference: what each skill does, how to use it and why it exists")]
    headings = [line for line in read(index).split("\n") if re.match(r"#{2,4} ", line)]
    return [Gap("skill-index", "error", ".claude/skills/README.md", "skill '%s' has no section" % name,
                "add a heading that names it, with what it does, how to use it and why it exists")
            for name in names if not any(re.search(r"(?<![\w-])%s(?![\w-])" % re.escape(name), h) for h in headings)]


def check_skill_frontmatter(root):
    """Every SKILL.md, shipped (skills/) or maintainer (.claude/skills/), needs frontmatter a strict YAML parser reads."""
    gaps = []
    paths = glob.glob(os.path.join(root, "skills", "*", "SKILL.md")) + glob.glob(os.path.join(root, ".claude", "skills", "*", "SKILL.md"))
    for path in sorted(paths):
        where = os.path.relpath(path, root)
        match = re.match(r"---\n(.*?)\n---\n", read(path), re.S)
        if not match:
            gaps.append(Gap("skill-frontmatter", "error", where, "no frontmatter block", "start the file with --- name, description ---"))
            continue
        fields = dict(re.findall(r"(?m)^([A-Za-z_-]+):[ \t]+(.*?)[ \t]*$", match.group(1)))
        for key in ("name", "description"):
            value = fields.get(key, "")
            if not value:
                gaps.append(Gap("skill-frontmatter", "error", where, "frontmatter has no %s" % key, "add it on one line"))
            elif value[0] not in "\"'|>" and (re.search(r":(\s|$)|\s#", value) or value[0] in "[]{}*&!%@`,"):
                gaps.append(Gap("skill-frontmatter", "error", where, "unquoted %s is not valid YAML (a ': ', a ' #' or a leading symbol)" % key,
                                "reword it or quote the whole value"))
        folder = os.path.basename(os.path.dirname(path))
        if fields.get("name") and fields["name"].strip("\"'") != folder:
            gaps.append(Gap("skill-frontmatter", "error", where, "name '%s' differs from the folder '%s'" % (fields["name"], folder), "make them equal"))
        if len(fields.get("description", "")) > 1024:
            gaps.append(Gap("skill-frontmatter", "error", where, "description is %d characters (the limit is 1024)" % len(fields["description"]), "shorten it"))
    return gaps


CHECKS = {
    "links": check_links,
    "surface": check_surface,
    "entry-points": check_entry_points,
    "changelog": check_changelog,
    "structure": check_structure,
    "examples": check_examples,
    "manifest": check_manifest,
    "skill-index": check_skill_index,
    "skill-frontmatter": check_skill_frontmatter,
}


def run(root, only=None):
    gaps = []
    for name, check in CHECKS.items():
        if only is None or name in only:
            gaps.extend(check(root))
    return gaps


def main(argv=None):
    parser = argparse.ArgumentParser(description="Find documentation gaps that can be proven mechanically.")
    parser.add_argument("--root", default=os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")))
    parser.add_argument("--format", choices=("text", "json"), default="text")
    parser.add_argument("--only", help="comma-separated checks: " + ", ".join(CHECKS))
    parser.add_argument("--map", action="store_true", help="print the feature map built from the example suites and exit")
    args = parser.parse_args(argv)
    only = set(args.only.split(",")) if args.only else None
    if only and not only <= set(CHECKS):
        parser.error("unknown check: %s" % ", ".join(sorted(only - set(CHECKS))))

    if args.map:
        entries = feature_map(args.root)
        if args.format == "json":
            print(json.dumps([dict(e, pages=sorted(e["pages"])) for e in entries], indent=2))
        else:
            for e in entries:
                print("%-28s %s" % (e["topic"], e["description"]))
                print("%-28s files: %s" % ("", ", ".join(f.replace("example/", "").replace("/TestCase", "") for f in e["files"])))
                print("%-28s docs : %s" % ("", ", ".join(sorted(e["pages"])) or "NONE"))
        return 0

    gaps = run(args.root, only)
    errors = [g for g in gaps if g.severity == "error"]
    if args.format == "json":
        print(json.dumps([g.as_dict() for g in gaps], indent=2))
    else:
        for g in sorted(gaps, key=lambda g: (g.severity != "error", g.check, g.where)):
            print("  %-7s [%s] %s: %s" % (g.severity.upper(), g.check, g.where, g.message))
            if g.fix:
                print("          fix: %s" % g.fix)
        print("%d error(s), %d warning(s)" % (len(errors), len(gaps) - len(errors)))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
