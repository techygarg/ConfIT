#!/usr/bin/env python3
"""Tests for check-website.py: each check is proven on a small throw-away repository, good and bad."""

import importlib.util
import json
import os
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("check_website", os.path.join(HERE, "check-website.py"))
cw = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cw)

CONFIG = """
const config = {
  title: 'ConfIT',
  url: 'https://example.github.io',
  baseUrl: '/ConfIT/',
  presets: [['classic', { docs: { path: '../doc', exclude: ['doc-strategy.md', 'Package.Readme.md'] } }]],
  themeConfig: { navbar: { items: [{href: 'https://www.nuget.org/packages/ConfIT/'}] } },
};
"""
SIDEBAR = """
const sidebars = { tutorialSidebar: [
  { type: 'category', label: 'Start', link: {type: 'generated-index', description: 'Begin.'}, items: ['one', 'two'] },
  { type: 'category', label: 'More', link: {type: 'generated-index', description: 'Further.'}, items: ['three', 'four'] },
] };
"""
PAGE = '<html><head><title>%s | ConfIT</title><meta data-rh=true name=description content="A page about %s, with enough words to read as a real summary sentence."></head><body><h1>%s</h1></body></html>'


def write(root, rel, text=""):
    path = os.path.join(root, *rel.split("/"))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text)


def repo(**overrides):
    """A consistent little repository: four published docs, one unpublished, a built site, two skills."""
    root = tempfile.mkdtemp()
    write(root, "website/docusaurus.config.js", CONFIG)
    write(root, "website/sidebars.js", SIDEBAR)
    for name in ("one", "two", "three", "four"):
        write(root, "doc/%s.md" % name, "# Page %s\n\nText.\n" % name)
        write(root, "website/build/docs/%s/index.html" % name, PAGE % (name, name, name))
    write(root, "doc/doc-strategy.md", "# internal\n")
    write(root, "website/build/index.html", "<html><head><title>ConfIT | Declarative testing</title><meta name=description content=\"Declarative API testing for .NET, with enough words to read as a real summary.\"></head><body><h1>Hi</h1></body></html>")
    documents = [{"i": i, "t": n, "u": "/ConfIT/docs/" + n} for i, n in enumerate(("one", "two", "three", "four"))]
    write(root, "website/build/search-index.json", json.dumps([{"documents": documents, "index": {}}]))
    write(root, "skills/a/SKILL.md", "---\nname: a\n---\n")
    write(root, "skills/b/SKILL.md", "---\nname: b\n---\n")
    write(root, "src/ConfIT/ConfIT.csproj", "<Project><PropertyGroup><PackageId>ConfIT</PackageId></PropertyGroup></Project>")
    for rel, text in overrides.items():
        write(root, rel, text)
    return root


def only(gaps, check):
    return [g for g in gaps if g.check == check]


class CleanRepository(unittest.TestCase):
    def test_Run_ConsistentRepository_ReportsNothing(self):
        gaps = cw.run(repo(), set(), no_build=True, live=False)

        self.assertEqual([], gaps, gaps)


class Install(unittest.TestCase):
    def site(self, modules, lock):
        site = os.path.join(tempfile.mkdtemp(), "website")
        os.makedirs(site)
        if lock is not None:
            write(site, "package-lock.json", "{}")
            os.utime(os.path.join(site, "package-lock.json"), (lock, lock))
        if modules is not None:
            write(site, "node_modules/.package-lock.json", "{}")
            os.utime(os.path.join(site, "node_modules", ".package-lock.json"), (modules, modules))
        return site

    def test_NeedsInstall_NoNodeModules_IsTrue(self):
        self.assertTrue(cw.needs_install(self.site(None, 100)))

    def test_NeedsInstall_LockFileNewerThanTheInstall_IsTrue(self):
        self.assertTrue(cw.needs_install(self.site(100, 200)))

    def test_NeedsInstall_InstallNewerThanTheLockFile_IsFalse(self):
        self.assertFalse(cw.needs_install(self.site(200, 100)))


class Routes(unittest.TestCase):
    def test_CheckRoutes_PublishedDocWithoutBuiltPage_IsAnError(self):
        root = repo(**{"doc/five.md": "# Five\n"})

        gaps = cw.check_routes(root)

        self.assertEqual(["doc/five.md"], [g.where for g in gaps])
        self.assertEqual("error", gaps[0].severity)

    def test_CheckRoutes_UnpublishedDocWithoutBuiltPage_IsFine(self):
        self.assertEqual([], cw.check_routes(repo()))

    def test_CheckRoutes_NoBuildAtAll_WarnsInsteadOfFailing(self):
        root = repo()
        for name in ("one", "two", "three", "four"):
            os.remove(os.path.join(root, "website", "build", "docs", name, "index.html"))
        os.remove(os.path.join(root, "website", "build", "index.html"))

        gaps = cw.check_routes(root)

        self.assertEqual(["warning"], [g.severity for g in gaps])

    def test_PublishedDocs_FrontMatterSlug_UsesItAsTheRoute(self):
        root = repo(**{"doc/one.md": "---\nslug: first\n---\n# One\n"})

        self.assertEqual("first", cw.published_docs(root)["one.md"])


class Sidebar(unittest.TestCase):
    def test_CheckSidebar_EntryNamingNoDoc_IsAnError(self):
        root = repo(**{"website/sidebars.js": SIDEBAR.replace("'four'", "'missing'")})

        gaps = cw.check_sidebar(root)

        self.assertEqual(["error"], [g.severity for g in gaps])
        self.assertIn("missing", gaps[0].message)

    def test_CheckSidebar_PageListedTwice_IsAnError(self):
        root = repo(**{"website/sidebars.js": SIDEBAR.replace("'three', 'four'", "'one', 'four'")})

        gaps = cw.check_sidebar(root)

        self.assertTrue(any("listed" in g.message and g.severity == "error" for g in gaps), gaps)

    def test_CheckSidebar_CategoryWithOneDoc_IsAWarning(self):
        root = repo(**{"website/sidebars.js": SIDEBAR.replace("'three', 'four'", "'three'")})

        gaps = cw.check_sidebar(root)

        self.assertEqual(["warning"], [g.severity for g in gaps])


class Search(unittest.TestCase):
    def test_CheckSearch_DocMissingFromTheIndex_IsAnError(self):
        root = repo()
        documents = [{"i": 0, "t": "one", "u": "/ConfIT/docs/one"}]
        write(root, "website/build/search-index.json", json.dumps([{"documents": documents}]))

        gaps = cw.check_search(root)

        self.assertEqual({"doc/two.md", "doc/three.md", "doc/four.md"}, {g.where for g in gaps})

    def test_CheckSearch_UnreadableIndexFormat_WarnsAboutTheCheck(self):
        root = repo(**{"website/build/search-index.json": '{"not": "a list"}'})

        gaps = cw.check_search(root)

        self.assertEqual(["warning"], [g.severity for g in gaps])


class RepoLinks(unittest.TestCase):
    def test_CheckLinks_LinkToAFileThatIsGone_NamesFileAndLine(self):
        root = repo(**{"doc/one.md": "# One\n\nSee [x](https://github.com/techygarg/ConfIT/blob/main/CHANGELOG.md#top).\n"})

        gaps = cw.check_links(root)

        self.assertEqual(["doc/one.md:3"], [g.where for g in gaps])

    def test_CheckLinks_LinkToAFileThatExists_IsFine(self):
        root = repo(**{"CHANGELOG.md": "x", "doc/one.md": "[x](https://github.com/techygarg/ConfIT/blob/main/CHANGELOG.md)"})

        self.assertEqual([], cw.check_links(root))

    def test_CheckLinks_DirectoryLink_IsFine(self):
        root = repo(**{"example/User.Api/x.cs": "", "website/src/pages/index.js": "to='https://github.com/techygarg/ConfIT/tree/main/example/User.Api'"})

        self.assertEqual([], cw.check_links(root))

    def test_CheckLinks_BrokenLinkInWebsiteSource_IsFound(self):
        root = repo(**{"website/src/pages/story.js": "href='https://github.com/techygarg/ConfIT/blob/main/LICENSE'"})

        self.assertEqual(["website/src/pages/story.js:1"], [g.where for g in cw.check_links(root)])


class Images(unittest.TestCase):
    def test_CheckImages_MissingImage_IsAnError(self):
        root = repo(**{"doc/one.md": "![flow](image/flow.png)\n"})

        gaps = cw.check_images(root)

        self.assertEqual(["error"], [g.severity for g in gaps])

    def test_CheckImages_UnusedImage_IsAWarning(self):
        root = repo(**{"doc/image/orphan.png": "x"})

        gaps = cw.check_images(root)

        self.assertEqual(["warning"], [g.severity for g in gaps])
        self.assertIn("orphan.png", gaps[0].where)

    def test_CheckImages_UsedImageWithAlt_IsFine(self):
        root = repo(**{"doc/image/flow.png": "x", "doc/one.md": "![the flow](image/flow.png)\n"})

        self.assertEqual([], cw.check_images(root))

    def test_CheckImages_ImageUsedOnlyByTheReadme_IsFine(self):
        root = repo(**{"doc/image/flow.png": "x", "README.md": "![the flow](./doc/image/flow.png)\n"})

        self.assertEqual([], cw.check_images(root))

    def test_CheckImages_EmptyAlt_IsAWarning(self):
        root = repo(**{"doc/image/flow.png": "x", "doc/one.md": "![](image/flow.png)\n"})

        self.assertEqual(["warning"], [g.severity for g in cw.check_images(root)])


class Claims(unittest.TestCase):
    def test_CheckClaims_WrongSkillCount_IsAnError(self):
        root = repo(**{"website/src/pages/index.js": "<p>Three agent skills ship with it.</p>"})

        gaps = cw.check_claims(root)

        self.assertEqual(["error"], [g.severity for g in gaps])
        self.assertIn("skills/ holds 2", gaps[0].message)

    def test_CheckClaims_RightSkillCount_IsFine(self):
        root = repo(**{"website/src/pages/index.js": "<p>two skills</p>"})

        self.assertEqual([], cw.check_claims(root))

    def test_CheckClaims_NugetLinkToAnotherPackage_IsAnError(self):
        root = repo(**{"website/src/pages/index.js": "to='https://www.nuget.org/packages/ConfIT.Old/'"})

        self.assertEqual(["error"], [g.severity for g in cw.check_claims(root)])


class Heads(unittest.TestCase):
    def test_CheckHeads_HomepageTitleIsOnlyTheSiteName_IsAWarning(self):
        root = repo(**{"website/build/index.html": "<title>ConfIT</title><meta name=description content=\"Declarative API testing for .NET, with enough words to read as a real summary.\"><h1>Hi</h1>"})

        gaps = cw.check_heads(root)

        self.assertEqual(["/"], [g.where for g in gaps])

    def test_CheckHeads_NoDescriptionAndTwoH1_ReportsBoth(self):
        root = repo(**{"website/build/docs/one/index.html": "<title>One | ConfIT</title><h1>a</h1><h1>b</h1>"})

        messages = sorted(g.message for g in cw.check_heads(root))

        self.assertEqual(["page has 2 h1 headings", "page has no meta description"], messages)

    def test_CheckHeads_DescriptionCutOffMidSentence_IsAWarning(self):
        page = '<title>One | ConfIT</title><meta data-rh=true name=description content="ConfIT ships three Agent Skills that teach a"><h1>a</h1>'
        root = repo(**{"website/build/docs/one/index.html": page})

        gaps = cw.check_heads(root)

        self.assertEqual(["the meta description is a fragment: only 44 characters: 'ConfIT ships three Agent Skills that teach a'"], [g.message for g in gaps])

    def test_CheckHeads_DescriptionEndingInAColon_IsAWarning(self):
        text = "There are three ways to wire a ConfIT test suite, ordered from least to most code:"
        root = repo(**{"website/build/docs/one/index.html": '<title>One | ConfIT</title><meta name="description" content="%s"><h1>a</h1>' % text})

        self.assertIn("colon", cw.check_heads(root)[0].message)

    def test_CheckHeads_DescriptionWithAStrippedPlaceholder_IsAWarning(self):
        text = "The same request pipeline (matchers, extract, {}, mocking) applies afterward exactly as it does for any other test."
        root = repo(**{"website/build/docs/one/index.html": '<title>One | ConfIT</title><meta name="description" content="%s"><h1>a</h1>' % text})

        self.assertIn("placeholder", cw.check_heads(root)[0].message)

    def test_MetaDescription_ContentBeforeName_IsRead(self):
        self.assertEqual("hello there", cw.meta_description('<meta content="hello there" name="description">'))

    def test_CheckHeads_ImageWithoutAlt_IsAWarning(self):
        root = repo(**{"website/build/docs/one/index.html": PAGE % ("one", "one", "one") + '<img src="x.png">'})

        self.assertTrue(any("alt" in g.message for g in cw.check_heads(root)))

    def test_CheckHeads_CategoryIndexPages_AreNotJudged(self):
        root = repo(**{"website/build/docs/category/start/index.html": "<title></title>"})

        self.assertEqual([], cw.check_heads(root))


class Live(unittest.TestCase):
    SITEMAP = "<urlset>%s</urlset>"

    def fetch(self, routes):
        body = self.SITEMAP % "".join("<loc>https://example.github.io%s</loc>" % r for r in routes)
        return lambda url: body

    def test_CheckLive_PageOnlyInTheLocalBuild_IsNotDeployedYet(self):
        root = repo()
        live = self.fetch(["/ConfIT", "/ConfIT/docs/one", "/ConfIT/docs/two", "/ConfIT/docs/three"])

        gaps = cw.check_live(root, fetch=live, deploy=lambda r: None)

        self.assertEqual(["warning"], [g.severity for g in gaps])
        self.assertTrue(gaps[0].where.endswith("/docs/four"), gaps)

    def test_CheckLive_PageOnlyOnTheLiveSite_IsStale(self):
        root = repo()
        routes = ["/ConfIT", "/ConfIT/docs/one", "/ConfIT/docs/two", "/ConfIT/docs/three", "/ConfIT/docs/four", "/ConfIT/docs/gone"]

        gaps = cw.check_live(root, fetch=self.fetch(routes), deploy=lambda r: None)

        self.assertEqual(["warning"], [g.severity for g in gaps])
        self.assertTrue(gaps[0].where.endswith("/docs/gone"))

    def test_CheckLive_CategoryIndexPageOnBothSides_IsNotReported(self):
        root = repo(**{"website/build/docs/category/start/index.html": "<title>Start</title>"})
        routes = ["/ConfIT", "/ConfIT/docs/one", "/ConfIT/docs/two", "/ConfIT/docs/three", "/ConfIT/docs/four", "/ConfIT/docs/category/start"]

        self.assertEqual([], cw.check_live(root, fetch=self.fetch(routes), deploy=lambda r: None))

    def test_CheckLive_FailedDeployRun_IsAnError(self):
        root = repo()
        routes = ["/ConfIT", "/ConfIT/docs/one", "/ConfIT/docs/two", "/ConfIT/docs/three", "/ConfIT/docs/four"]

        gaps = cw.check_live(root, fetch=self.fetch(routes), deploy=lambda r: "completed failure")

        self.assertEqual(["error"], [g.severity for g in gaps])

    def test_CheckLive_NetworkDown_WarnsAndDoesNotFail(self):
        def offline(url):
            raise OSError("no route")

        gaps = cw.check_live(repo(), fetch=offline, deploy=lambda r: None)

        self.assertEqual(["warning"], [g.severity for g in gaps])


class Cli(unittest.TestCase):
    def test_Main_ErrorsPresent_ExitsOne(self):
        root = repo(**{"doc/five.md": "# Five\n"})

        self.assertEqual(1, cw.main(["--root", root, "--no-build", "--format", "json"]))

    def test_Main_CleanRepository_ExitsZero(self):
        self.assertEqual(0, cw.main(["--root", repo(), "--no-build"]))

    def test_Inventory_ListsEachPublishedPageWithItsCategory(self):
        text = cw.inventory(repo())

        self.assertIn("one.md", text)
        self.assertIn("Start", text)
        self.assertNotIn("doc-strategy", text)


if __name__ == "__main__":
    unittest.main(verbosity=1)
