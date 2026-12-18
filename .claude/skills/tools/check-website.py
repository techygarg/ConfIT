#!/usr/bin/env python3
"""
check-website.py — find website problems that can be proven mechanically.

The site (website/, Docusaurus) renders doc/ in place, so what a reader sees is the result of the
docs, the sidebar, the config, the rewrite plugin and the build. This script checks that result, not
the prose: whether the site builds clean, every published page has a route and is searchable, the
links into the repository point at files that exist, and the page heads are fit to be found.

ERRORS (exit code 1) — provable problems:

  * the site does not build, or the build prints a warning from the repo-link rewriter (a doc links to a
    repository path that does not exist; the build keeps going, so nothing else would notice)
  * a published doc page with no built route, or one the search index does not list
  * a sidebar entry that names no doc, or a doc the sidebar lists twice
  * a github.com/.../blob|tree/main/... link in website/ or doc/ whose target is not in the repository
  * an image a doc references that does not exist
  * a "N skills" claim in website/ that disagrees with the number of skills in skills/
  * the NuGet package link names a different package than the library builds
  * with --live: the last Deploy Docs run on main failed

WARNINGS — likely improvements, never fail the run:

  * a sidebar category with fewer than two docs (the sidebar's own rule: a lone card lays out lopsided)
  * a built page with no <title>, no meta description (or one that is a fragment: very short, ending in a colon, or holding a stripped `{}`), no h1 or more than one, or an image without alt
  * the homepage <title> is only the site name (nothing for a search result to say)
  * a doc image no page and not the README uses
  * a build warning that is not the rewriter's
  * with --live: a page in the local build that the live site lacks (not deployed yet), or the reverse

Usage:
    python3 .claude/skills/tools/check-website.py [--root DIR] [--format text|json] [--no-build] [--live]
                                                  [--only CHECK[,CHECK...]]
    python3 .claude/skills/tools/check-website.py --inventory      # pages: sidebar category, title, route

CHECK is one of: build, routes, sidebar, search, links, images, claims, heads, live.
`--no-build` reuses website/build; without it the site is built first (npm ci once, then npm run build).
`--live` is the only check that uses the network beyond the build. Judgement calls (does the hero still
say what the library does? do the homepage cards undersell it? what would make the site better?) belong
to the confit-website skill, which runs this script first and reasons about what it cannot see.
"""

import argparse
import glob
import json
import os
import re
import shutil
import subprocess
import sys
import urllib.request
from collections import namedtuple

Gap = namedtuple("Gap", "check severity where message fix")

NUMBER_WORDS = {"one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7, "eight": 8}
REPO_URL = re.compile(r"https://github\.com/techygarg/ConfIT/(?:blob|tree)/main/([^\s)\"'<>#]+)")
CHECKS = ["build", "routes", "sidebar", "search", "links", "images", "claims", "heads", "live"]


def read(path):
    with open(path, encoding="utf-8") as handle:
        return handle.read()


def exists(*parts):
    return os.path.exists(os.path.join(*parts))


#region Site facts, read from the files the site is built from

def site_config(root):
    path = os.path.join(root, "website", "docusaurus.config.js")
    return read(path) if os.path.isfile(path) else ""


def excluded_docs(root):
    """The doc files docusaurus.config.js keeps off the site (`exclude: [...]` of the docs preset)."""
    match = re.search(r"exclude:\s*\[([^\]]*)\]", site_config(root))
    return set(re.findall(r"['\"]([^'\"]+)['\"]", match.group(1))) if match else set()


def published_docs(root):
    """Doc file name -> route id, for every doc/*.md the site publishes."""
    skip = excluded_docs(root)
    docs = {}
    for path in sorted(glob.glob(os.path.join(root, "doc", "*.md"))):
        name = os.path.basename(path)
        if name in skip:
            continue
        front = re.match(r"---\n(.*?)\n---", read(path), re.S)
        slug = re.search(r"^(?:slug|id):\s*/?([\w./-]+)\s*$", front.group(1), re.M) if front else None
        docs[name] = slug.group(1) if slug else name[:-3]
    return docs


def site_base(root):
    config = site_config(root)
    url = re.search(r"\burl:\s*'([^']+)'", config)
    base = re.search(r"baseUrl:\s*'([^']+)'", config)
    return (url.group(1) if url else ""), (base.group(1) if base else "/")


def sidebar_categories(root):
    """[(label, description, [doc ids])] read from website/sidebars.js."""
    path = os.path.join(root, "website", "sidebars.js")
    if not os.path.isfile(path):
        return []
    text = read(path)
    found = []
    for block in re.split(r"type:\s*'category'", text)[1:]:
        label = re.search(r"label:\s*'((?:[^'\\]|\\.)*)'", block)
        desc = re.search(r"description:\s*'((?:[^'\\]|\\.)*)'", block)
        items = re.search(r"items:\s*\[([^\]]*)\]", block)
        found.append((label.group(1) if label else "?", desc.group(1) if desc else "",
                      re.findall(r"'([^']+)'", items.group(1)) if items else []))
    return found


def built_pages(root):
    """Route (/docs/x, /, /story) -> path of the built index.html."""
    build = os.path.join(root, "website", "build")
    pages = {}
    for path in glob.glob(os.path.join(build, "**", "index.html"), recursive=True):
        route = "/" + os.path.relpath(os.path.dirname(path), build).replace(os.sep, "/")
        pages["/" if route == "/." else route] = path
    return pages

#endregion


#region The checks

def needs_install(site):
    """True when node_modules is missing or older than package-lock.json (a Dependabot bump or a pull changed it)."""
    marker = os.path.join(site, "node_modules", ".package-lock.json")
    lock = os.path.join(site, "package-lock.json")
    if not os.path.isfile(marker):
        return True
    return os.path.isfile(lock) and os.path.getmtime(lock) > os.path.getmtime(marker)


def check_build(root, no_build):
    site = os.path.join(root, "website")
    if no_build or not os.path.isfile(os.path.join(site, "package.json")):
        return []
    if shutil.which("npm") is None:
        return [Gap("build", "error", "website", "npm is not installed, so the site cannot be built", "install Node 20+ or pass --no-build")]
    gaps = []
    if needs_install(site):
        install = subprocess.run(["npm", "ci", "--no-audit", "--no-fund"], cwd=site, capture_output=True, text=True)
        if install.returncode != 0:
            return [Gap("build", "error", "website", "npm ci failed: " + install.stderr.strip().split("\n")[-1], "fix package-lock.json or the registry access")]
    result = subprocess.run(["npm", "run", "build"], cwd=site, capture_output=True, text=True)
    output = result.stdout + "\n" + result.stderr
    if result.returncode != 0:
        tail = [line for line in output.strip().split("\n") if line.strip()][-3:]
        gaps.append(Gap("build", "error", "website", "the site does not build: " + " | ".join(tail), "fix the first error above, then rebuild"))
    for line in output.split("\n"):
        if "[rewrite-repo-links] WARNING" in line:
            gaps.append(Gap("build", "error", "website/src/remark/rewrite-repo-links.js", line.strip(),
                            "correct the link in the doc it names, or restore the file it points at"))
        elif re.search(r"\[WARNING\]", line):
            gaps.append(Gap("build", "warning", "website", line.strip(), "read the warning; it is often a dependency about to break"))
    return gaps


def check_routes(root):
    gaps = []
    pages = built_pages(root)
    if not pages:
        return [Gap("routes", "warning", "website/build", "there is no build to read", "run without --no-build, or build the site first")]
    for name, route_id in published_docs(root).items():
        if "/docs/" + route_id not in pages:
            gaps.append(Gap("routes", "error", "doc/" + name, "published page has no built route /docs/%s" % route_id,
                            "build the site; if it is still missing, check the file's front matter and website/docusaurus.config.js `exclude`"))
    return gaps


def check_sidebar(root):
    gaps = []
    docs = {route_id for route_id in published_docs(root).values()}
    seen = {}
    for label, _desc, items in sidebar_categories(root):
        if len(items) < 2:
            gaps.append(Gap("sidebar", "warning", "website/sidebars.js", "category '%s' holds %d doc(s)" % (label, len(items)),
                            "a category needs two or more docs, or its card lays out lopsided: merge it into a neighbour"))
        for item in items:
            if item not in docs:
                gaps.append(Gap("sidebar", "error", "website/sidebars.js", "category '%s' lists '%s', which is not a published doc" % (label, item),
                                "fix the id (the file name without .md) or remove the entry"))
            if item in seen:
                gaps.append(Gap("sidebar", "error", "website/sidebars.js", "'%s' is listed in '%s' and in '%s'" % (item, seen[item], label), "list a page once"))
            seen[item] = label
    return gaps


def check_search(root):
    path = os.path.join(root, "website", "build", "search-index.json")
    if not os.path.isfile(path):
        return []
    _url, base = site_base(root)
    try:
        indexed = {doc["u"] for part in json.loads(read(path)) for doc in part.get("documents", [])}
    except (ValueError, KeyError, TypeError, AttributeError):
        return [Gap("search", "warning", "website/build/search-index.json", "the search index is not in the format this check reads",
                    "the search plugin changed; update check_search")]
    gaps = []
    for name, route_id in published_docs(root).items():
        if base.rstrip("/") + "/docs/" + route_id not in indexed:
            gaps.append(Gap("search", "error", "doc/" + name, "page is not in the search index", "check the search plugin's docsDir in website/docusaurus.config.js"))
    return gaps


def check_links(root):
    """A github.com/.../main/<path> link anywhere the site or the docs say it must point at a file that exists."""
    gaps = []
    files = glob.glob(os.path.join(root, "doc", "*.md")) + [os.path.join(root, "website", "docusaurus.config.js")]
    for ext in ("js", "jsx", "md", "mdx"):
        files += glob.glob(os.path.join(root, "website", "src", "**", "*." + ext), recursive=True)
    for path in sorted(set(files)):
        if not os.path.isfile(path):
            continue
        for number, line in enumerate(read(path).split("\n"), 1):
            for match in REPO_URL.finditer(line):
                target = match.group(1).rstrip("/.,;")
                if not exists(root, *target.split("/")):
                    gaps.append(Gap("links", "error", "%s:%d" % (os.path.relpath(path, root), number),
                                    "links to %s on main, which is not in the repository" % target, "fix the path, or restore the file"))
    return gaps


def check_images(root):
    gaps = []
    referenced = set()
    for path in sorted(glob.glob(os.path.join(root, "doc", "*.md"))):
        text = read(path)
        for alt, src in re.findall(r"!\[([^\]]*)\]\(([^)\s]+)", text):
            if re.match(r"[a-z]+:", src):
                continue
            target = os.path.normpath(os.path.join(os.path.dirname(path), src.split("#")[0]))
            referenced.add(target)
            if not os.path.isfile(target):
                gaps.append(Gap("images", "error", os.path.relpath(path, root), "image '%s' does not exist" % src, "fix the path or add the file"))
            elif not alt.strip():
                gaps.append(Gap("images", "warning", os.path.relpath(path, root), "image '%s' has no alt text" % src, "describe it for a screen reader"))
    # The README is the repository's front page and shows doc/ images too: an image it uses is not orphaned.
    readme = os.path.join(root, "README.md")
    if os.path.isfile(readme):
        for src in re.findall(r"!\[[^\]]*\]\(([^)\s]+)", read(readme)):
            if not re.match(r"[a-z]+:", src):
                referenced.add(os.path.normpath(os.path.join(root, src.split("#")[0])))
    for image in sorted(glob.glob(os.path.join(root, "doc", "image", "*"))):
        if os.path.normpath(image) not in referenced:
            gaps.append(Gap("images", "warning", os.path.relpath(image, root), "no page or README uses this image", "use it where it explains something, or delete it"))
    return gaps


def check_claims(root):
    """Numbers the site states about the repository."""
    gaps = []
    skills = len(glob.glob(os.path.join(root, "skills", "*", "SKILL.md")))
    files = [os.path.join(root, "website", "docusaurus.config.js")]
    for ext in ("js", "jsx", "md", "mdx"):
        files += glob.glob(os.path.join(root, "website", "src", "**", "*." + ext), recursive=True)
    for path in files:
        if not os.path.isfile(path):
            continue
        for number, line in enumerate(read(path).split("\n"), 1):
            for match in re.finditer(r"\b(one|two|three|four|five|six|seven|eight|\d+)\s+(?:agent\s+)?skills\b", line, re.I):
                word = match.group(1).lower()
                claimed = NUMBER_WORDS.get(word) or (int(word) if word.isdigit() else None)
                if skills and claimed and claimed != skills:
                    gaps.append(Gap("claims", "error", "%s:%d" % (os.path.relpath(path, root), number),
                                    "says %s skills but skills/ holds %d" % (word, skills), "correct the count"))
    csproj = os.path.join(root, "src", "ConfIT", "ConfIT.csproj")
    package = os.path.splitext(os.path.basename(csproj))[0] if os.path.isfile(csproj) else None
    if package:
        declared = re.search(r"<PackageId>([^<]+)</PackageId>", read(csproj))
        package = declared.group(1) if declared else package
        for found in re.findall(r"nuget\.org/packages/([A-Za-z0-9_.-]+)", site_config(root) + "".join(
                read(p) for p in glob.glob(os.path.join(root, "website", "src", "**", "*.js"), recursive=True))):
            if found.lower() != package.lower():
                gaps.append(Gap("claims", "error", "website", "links to the NuGet package '%s' but the library builds '%s'" % (found, package),
                                "point the link at the real package"))
    return gaps


def meta_description(html):
    """The page's meta description, or None. Tolerates quoted and unquoted attributes in either order."""
    for pattern in (r"<meta[^>]*\bname=\"?description\"?[^>]*\bcontent=(?:\"([^\"]*)\"|([^\s>]+))",
                    r"<meta[^>]*\bcontent=(?:\"([^\"]*)\"|([^\s>]+))[^>]*\bname=\"?description\"?"):
        match = re.search(pattern, html)
        if match:
            return (match.group(1) if match.group(1) is not None else match.group(2)).strip()
    return None


def description_defect(text):
    """Why a meta description is a fragment rather than a summary, or None."""
    if len(text) < 60:
        return "only %d characters: %r" % (len(text), text)
    if text.rstrip().endswith(":"):
        return "ends with a colon, so it is a lead-in to a list: %r" % text[-60:]
    if "{}" in text or "{{" in text:
        return "contains an empty placeholder where inline code was stripped: %r" % text[:100]
    return None


def check_heads(root):
    gaps = []
    pages = built_pages(root)
    title_of_site = re.search(r"\btitle:\s*'([^']+)'", site_config(root))
    for route, path in sorted(pages.items()):
        if route in ("/404.html",) or route.startswith("/docs/category/") or route == "/search":
            continue
        html = read(path)
        title = re.search(r"<title[^>]*>([^<]*)</title>", html)
        if not title or not title.group(1).strip():
            gaps.append(Gap("heads", "warning", route, "page has no <title>", "give the page a title in its front matter or heading"))
        elif route == "/" and title_of_site and title.group(1).strip() == title_of_site.group(1):
            gaps.append(Gap("heads", "warning", route, "the homepage <title> is only '%s'" % title.group(1).strip(),
                            "pass a title or tagline to <Layout> so a search result says what the site is"))
        description = meta_description(html)
        if description is None:
            gaps.append(Gap("heads", "warning", route, "page has no meta description", "front matter `description:` or a clear first paragraph"))
        else:
            defect = description_defect(description)
            if defect:
                gaps.append(Gap("heads", "warning", route, "the meta description is a fragment: " + defect,
                                "give the doc a `description:` in its front matter (a confit-docs change), or open with a plain summary sentence"))
        h1 = len(re.findall(r"<h1[\s>]", html))
        if h1 != 1:
            gaps.append(Gap("heads", "warning", route, "page has %d h1 headings" % h1, "one h1 per page"))
        for tag in re.findall(r"<img\b[^>]*>", html):
            if "alt=" not in tag:
                gaps.append(Gap("heads", "warning", route, "an <img> has no alt attribute: " + tag[:80], "add alt text, or alt=\"\" for decoration"))
    return gaps


def http_get(url, timeout=15):
    request = urllib.request.Request(url, headers={"User-Agent": "confit-check-website"})
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return response.read().decode("utf-8", "replace")


def last_deploy_conclusion(root):
    if shutil.which("gh") is None:
        return None
    result = subprocess.run(["gh", "run", "list", "--workflow", "deploy-docs.yml", "--branch", "main", "--limit", "1",
                             "--json", "conclusion,status", "--jq", ".[0] | (.status + \" \" + (.conclusion // \"\"))"],
                            cwd=root, capture_output=True, text=True)
    return result.stdout.strip() if result.returncode == 0 and result.stdout.strip() else None


def check_live(root, fetch=http_get, deploy=last_deploy_conclusion):
    url, base = site_base(root)
    gaps = []
    state = deploy(root)
    if state and state.startswith("completed") and "success" not in state:
        gaps.append(Gap("live", "error", ".github/workflows/deploy-docs.yml", "the last Deploy Docs run on main ended '%s'" % state.strip(), "open the run, fix it, re-run"))
    try:
        live = set(re.findall(r"<loc>([^<]+)</loc>", fetch(url.rstrip("/") + base.rstrip("/") + "/sitemap.xml")))
    except Exception as error:  # the network is not the repository's fault
        return gaps + [Gap("live", "warning", url, "could not read the live sitemap: %s" % error, "check the connection, or that Pages is enabled")]
    prefix = url.rstrip("/") + base.rstrip("/")
    skipped = ("/404.html", "/search")
    local = {prefix + route.rstrip("/") for route in built_pages(root) if route not in skipped}
    published = {u.rstrip("/") for u in live}
    for route in sorted(local - published):
        gaps.append(Gap("live", "warning", route, "in the local build but not on the live site", "not deployed yet, or the last deploy failed"))
    for route in sorted(published - local - {prefix + "/search"}):
        gaps.append(Gap("live", "warning", route, "on the live site but not in the local build", "a page that was removed and is still served; check the deploy"))
    return gaps

#endregion


def inventory(root):
    docs = published_docs(root)
    where = {item: label for label, _d, items in sidebar_categories(root) for item in items}
    _url, base = site_base(root)
    indexed = set()
    index = os.path.join(root, "website", "build", "search-index.json")
    if os.path.isfile(index):
        try:
            indexed = {d["u"] for part in json.loads(read(index)) for d in part.get("documents", [])}
        except (ValueError, KeyError, TypeError):
            pass
    lines = ["%-34s %-26s %5s  %s" % ("page", "sidebar category", "lines", "title (first heading) / search")]
    for name, route_id in docs.items():
        text = read(os.path.join(root, "doc", name))
        heading = re.search(r"^#\s+(.+)$", text, re.M)
        lines.append("%-34s %-26s %5d  %s%s" % (name, where.get(route_id, "(not in sidebar)"), text.count("\n") + 1,
                                              heading.group(1) if heading else "(no h1)",
                                              "" if (base.rstrip("/") + "/docs/" + route_id) in indexed or not indexed else "   [not searchable]"))
    return "\n".join(lines)


def run(root, only, no_build, live):
    todo = {
        "build": lambda: check_build(root, no_build), "routes": lambda: check_routes(root), "sidebar": lambda: check_sidebar(root),
        "search": lambda: check_search(root), "links": lambda: check_links(root), "images": lambda: check_images(root),
        "claims": lambda: check_claims(root), "heads": lambda: check_heads(root), "live": lambda: check_live(root),
    }
    gaps = []
    for name in CHECKS:
        if (only and name not in only) or (name == "live" and not live and not only):
            continue
        gaps += todo[name]()
    return gaps


def main(argv=None):
    parser = argparse.ArgumentParser(description="Find website problems that can be proven mechanically.")
    parser.add_argument("--root", default=os.getcwd())
    parser.add_argument("--format", choices=["text", "json"], default="text")
    parser.add_argument("--only", default="")
    parser.add_argument("--no-build", action="store_true", help="reuse website/build instead of building the site first")
    parser.add_argument("--live", action="store_true", help="also compare with the deployed site (network)")
    parser.add_argument("--inventory", action="store_true", help="print the published pages and where they sit, then exit")
    args = parser.parse_args(argv)
    root = os.path.abspath(args.root)
    if args.inventory:
        print(inventory(root))
        return 0
    only = {name for name in args.only.split(",") if name}
    unknown = only - set(CHECKS)
    if unknown:
        parser.error("unknown check(s): " + ", ".join(sorted(unknown)))
    gaps = run(root, only, args.no_build, args.live)
    errors = [g for g in gaps if g.severity == "error"]
    warnings = [g for g in gaps if g.severity == "warning"]
    if args.format == "json":
        print(json.dumps([g._asdict() for g in gaps], indent=2))
    else:
        for gap in errors + warnings:
            print("  %s [%s] %s: %s\n          fix: %s" % (gap.severity.upper(), gap.check, gap.where, gap.message, gap.fix))
        print("%d error(s), %d warning(s)" % (len(errors), len(warnings)))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
