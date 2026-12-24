#!/usr/bin/env python3
"""
Tests for tools/check-testcases.py and tools/verify-suite.sh: proof that the checkers REPORT what they claim to,
not only that they stay quiet on the valid example suites (`make skills` proves that half).

Every case writes the smallest broken suite and asserts the level (ERROR or WARN), the text and the exit code of
what the checker says, then the same suite made valid, which must say nothing. check-testcases.py runs in each YAML
reading mode that exists on the machine: the bundled reader (PyYAML hidden) and PyYAML, when it is installed. The
run prints which modes ran.

    python3 tools/test_check_testcases.py          (or: make tools.check)

Standard library only; Python 3.9 or later; bash for verify-suite.sh.
"""

import contextlib
import copy
import importlib.util
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

TOOLS = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(TOOLS)
CHECKER = os.path.join(TOOLS, "check-testcases.py")
VERIFIER = os.path.join(TOOLS, "verify-suite.sh")
EXAMPLES = ("example/User.ComponentTests", "example/User.IntegrationTests", "example/User.ComponentTests.AppLauncher")


def _load_checker():
    spec = importlib.util.spec_from_file_location("check_testcases", CHECKER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


CHECK = _load_checker()


def _pyyaml_installed():
    try:
        import yaml  # noqa: F401
        return True
    except ImportError:
        return False


BUNDLED, PYYAML = "bundled reader", "PyYAML"
MODES = [BUNDLED] + ([PYYAML] if _pyyaml_installed() else [])


def setUpModule():
    print("check-testcases.py modes run: %s" % ", ".join(MODES), file=sys.stderr)
    if PYYAML not in MODES:
        print("check-testcases.py mode left out: PyYAML is not installed (pip install pyyaml); only the bundled "
              "reader was tested", file=sys.stderr)


# ------------------------------------------------------------------------------------------------ YAML writer


def _scalar(value):
    if value is True:
        return "true"
    if value is False:
        return "false"
    if value is None:
        return "null"
    if isinstance(value, str):
        return json.dumps(value)
    if isinstance(value, dict):
        return "{}"
    if isinstance(value, list):
        return "[]"
    return str(value)


def to_yaml(value, indent=0):
    """Block YAML for a dict / list / scalar structure, every text double-quoted, so the same structure is read the
    same way by the bundled reader and by PyYAML."""
    pad = "  " * indent
    lines = []
    if isinstance(value, dict):
        for key, item in value.items():
            if isinstance(item, (dict, list)) and item:
                lines.append("%s%s:" % (pad, key))
                lines.extend(to_yaml(item, indent + 1))
            else:
                lines.append("%s%s: %s" % (pad, key, _scalar(item)))
    else:
        for item in value:
            if isinstance(item, (dict, list)) and item:
                inner = to_yaml(item, indent + 1)
                lines.append("%s- %s" % (pad, inner[0].lstrip()))
                lines.extend(inner[1:])
            else:
                lines.append("%s- %s" % (pad, _scalar(item)))
    return lines


def yaml_text(value):
    return "\n".join(to_yaml(value)) + "\n"


# --------------------------------------------------------------------------------------------- suite builder

COMPONENT_CONFIG = {"component": {
    "api": {"url": "http://localhost:5000"},
    "mock": {"url": "http://localhost:5001"},
    "filter": {"strategy": "tags", "envVariable": "TEST_TAGS"},
    "folders": {"requestBody": "TestCase/Request", "responseBody": "TestCase/Response"},
}}

INTEGRATION_CONFIG = {"integration": {"default": "local", "local": {"api": {"url": "http://localhost:5000"}}}}


def valid_test():
    return {"tags": ["smoke"], "api": {"request": {"method": "GET", "path": "/users/1"},
                                       "response": {"statusCode": 200, "body": {"id": 1}}}}


def stub(**overrides):
    interaction = {"request": {"method": "GET", "path": "/orders"}, "response": {"statusCode": 200, "body": {"n": 1}}}
    interaction.update(overrides)
    return interaction


def with_mock(*interactions, **mock_keys):
    def mutate(test):
        test["mock"] = dict({"interactions": list(interactions) or [stub()]}, **mock_keys)
    return mutate


class Suite:
    """A temporary suite folder: suite.config.yaml, the test files and any other file a case needs."""

    def __init__(self, tests=None, config=None, files=None):
        self.directory = tempfile.mkdtemp(prefix="confit-tools-test-")
        config = COMPONENT_CONFIG if config is None else config
        self.write("suite.config.yaml", config if isinstance(config, str) else yaml_text(config))
        for name, content in (files or {}).items():
            self.write(name, content)
        if tests is not None:
            self.write("TestCase/tests.yaml", yaml_text(tests))

    def write(self, relative, content):
        path = os.path.join(self.directory, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(content)

    def remove(self):
        shutil.rmtree(self.directory, ignore_errors=True)


FINDING = re.compile(r"^  (ERROR|WARN)\s+(.*)$")


def run_checker(directory, mode):
    """Runs check-testcases.py main() in the given reading mode. Returns (exit code, [(level, text)], stdout+stderr)."""
    out, err = io.StringIO(), io.StringIO()
    hide_yaml = mock.patch.dict(sys.modules, {"yaml": None}) if mode == BUNDLED else contextlib.nullcontext()
    with hide_yaml, mock.patch.object(sys, "argv", ["check-testcases.py", directory]), \
            contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        code = CHECK.main()
    findings = [(m.group(1), m.group(2)) for m in (FINDING.match(line) for line in out.getvalue().splitlines()) if m]
    return code, findings, out.getvalue() + err.getvalue()


def load(text, mode, notes=None):
    """CHECK.load_yaml in the given reading mode."""
    hide_yaml = mock.patch.dict(sys.modules, {"yaml": None}) if mode == BUNDLED else contextlib.nullcontext()
    with hide_yaml:
        return CHECK.load_yaml(text, notes)


class CheckerCase(unittest.TestCase):
    """One table of cases, run once per reading mode. A case is (name, tests, expected) with an optional config and
    files; `tests` may be a callable that edits a valid test, expected is a list of (level, text) findings, exactly."""

    def assert_case(self, mode, name, tests, expected, config=None, files=None):
        if callable(tests):
            test = valid_test()
            tests(test)
            tests = {"Get_User": test}
        suite = Suite(tests, config, files)
        try:
            code, findings, output = run_checker(suite.directory, mode)
        finally:
            suite.remove()
        expected = expected.get(mode, expected.get("*", [])) if isinstance(expected, dict) else expected
        with self.subTest(mode=mode, case=name):
            self.assertEqual(len(expected), len(findings), "findings differ:\n" + output)
            for (level, text), (got_level, got_text) in zip(expected, findings):
                self.assertEqual(level, got_level, output)
                self.assertIn(text, got_text, output)
            self.assertEqual(1 if any(level == "ERROR" for level, _ in expected) else 0, code, output)

    def run_table(self, table):
        for mode in MODES:
            for row in table:
                name, tests, expected = row[0], row[1], row[2]
                extra = row[3] if len(row) > 3 else {}
                self.assert_case(mode, name, tests, expected, **extra)


def set_in(path, value):
    """An edit of a valid test: set the value at a dotted path (api.response.statusCode), creating the maps."""
    def mutate(test):
        node = test
        keys = path.split(".")
        for key in keys[:-1]:
            node = node.setdefault(key, {})
        node[keys[-1]] = value
    return mutate


def drop(path):
    def mutate(test):
        node = test
        keys = path.split(".")
        for key in keys[:-1]:
            node = node[key]
        del node[keys[-1]]
    return mutate


def edit(*mutations):
    def mutate(test):
        for one in mutations:
            one(test)
    return mutate


def matcher(**keys):
    return set_in("api.response.matcher", keys)


def assertion(**entry):
    return matcher(**{"assert": [dict({"path": "$.body.id"}, **entry)]})


def mock_response(**keys):
    return with_mock(stub(response=dict({"statusCode": 200}, **keys)))


# ----------------------------------------------------------------------------------------------- the cases


class StructureTests(CheckerCase):
    def test_a_valid_test_says_nothing(self):
        self.run_table([("valid", valid_test_file(), [])])

    def test_definition_errors(self):
        self.run_table([
            ("no request",        drop("api.request"),            [("ERROR", "api.request is missing")]),
            ("no method",         drop("api.request.method"),     [("ERROR", "api.request.method is missing")]),
            ("no path",           drop("api.request.path"),       [("ERROR", "api.request.path is missing")]),
            ("graphql, no query", edit(drop("api.request.method"), set_in("api.request.graphql", {"operationName": "X"})),
                                  [("ERROR", "graphql block sets neither 'query' nor 'queryFromFile'")]),
            ("graphql with query", edit(drop("api.request.method"), set_in("api.request.graphql", {"query": "{ a }"})), []),
            ("no response",       drop("api.response"),           [("ERROR", "api.response is missing")]),
            ("no status code",    drop("api.response.statusCode"), [("ERROR", "api.response.statusCode is missing")]),
            ("bodyText a number", set_in("api.response.bodyText", 5),
                                  [("WARN", "api.response.bodyText is not text")]),
            ("bodyText a text",   set_in("api.response.bodyText", "five"), []),
            ("delayMs on the response", set_in("api.response.delayMs", 5),
                                  [("ERROR", "api.response.delayMs applies to mock responses only")]),
            ("fault on the response", set_in("api.response.fault", "emptyResponse"),
                                  [("ERROR", "api.response.fault applies to mock responses only")]),
            ("contentType on the response", set_in("api.response.contentType", "text/plain"),
                                  [("ERROR", "api.response.contentType applies to mock responses only")]),
            ("response header a list", set_in("api.response.headers", {"X-Id": [1]}),
                                  [("ERROR", "api.response.headers['X-Id'] must be a value")]),
            ("response header null", set_in("api.response.headers", {"X-Id": None}), []),
            ("response headers not a mapping", set_in("api.response.headers", ["X-Id"]),
                                  [("ERROR", "api.response.headers must be a mapping")]),
        ])

    def test_warnings(self):
        self.run_table([
            ("2xx without a body", drop("api.response.body"), [("WARN", "api.response has no 'body'")]),
            ("204 without a body", edit(drop("api.response.body"), set_in("api.response.statusCode", 204)), []),
            ("2xx with bodyText",   edit(drop("api.response.body"), set_in("api.response.bodyText", "ok")), []),
            ("untagged test",       drop("tags"), [("WARN", "no 'tags:'")]),
            ("untagged, no tag filter", drop("tags"), [], {"config": {"component": {"api": {"url": "http://x"}}}}),
        ])

    def test_pacing(self):
        self.run_table([
            ("retry not a mapping",  set_in("api.retry", 3), [("ERROR", "api.retry must be a mapping")]),
            ("retry without attempts", set_in("api.retry", {"intervalMs": 10}),
                                      [("ERROR", "api.retry.attempts is required")]),
            ("attempts zero",        set_in("api.retry", {"attempts": 0}), [("ERROR", "api.retry.attempts must be 1 or more")]),
            ("attempts text",        set_in("api.retry", {"attempts": "two"}),
                                      [("ERROR", "api.retry.attempts must be a whole number")]),
            ("interval negative",    set_in("api.retry", {"attempts": 2, "intervalMs": -1}),
                                      [("ERROR", "api.retry.intervalMs must be 0 or more")]),
            ("delayBeforeMs text",   set_in("api.delayBeforeMs", "soon"), [("ERROR", "api.delayBeforeMs must be a whole number")]),
            ("delayAfterMs negative", set_in("api.delayAfterMs", -5), [("ERROR", "api.delayAfterMs must be 0 or more")]),
            ("timeoutMs zero",       set_in("api.request.timeoutMs", 0), [("ERROR", "api.request.timeoutMs must be 1 or more")]),
            ("valid pacing",         edit(set_in("api.retry", {"attempts": 3, "intervalMs": 50}),
                                          set_in("api.delayBeforeMs", 10), set_in("api.delayAfterMs", 0),
                                          set_in("api.request.timeoutMs", 1000)), []),
        ])


def valid_test_file():
    return lambda test: None


class SuiteConfigTests(CheckerCase):
    def test_mock_needs_a_mock_server(self):
        self.run_table([
            ("mock in an integration suite", with_mock(),
             [("WARN", "'mock:' block in an integration suite: no mock server runs there, so ConfIT ignores the stubs")],
             {"config": INTEGRATION_CONFIG}),
            ("mock without component.mock.url", with_mock(),
             [("WARN", "sets no component.mock.url: no mock server runs there")],
             {"config": {"component": {"api": {"url": "http://x"}}}}),
            ("strict in an integration suite", with_mock(strict=True),
             [("ERROR", "mock.strict checks the calls the service makes, but an integration suite runs no mock server")],
             {"config": INTEGRATION_CONFIG}),
            ("verify in an integration suite", with_mock(stub(verify={"count": 1})),
             [("ERROR", "verify checks the calls the service makes, but an integration suite runs no mock server")],
             {"config": INTEGRATION_CONFIG}),
            ("verify without component.mock.url", with_mock(stub(verify={"count": 1})),
             [("ERROR", "verify checks the calls the service makes")],
             {"config": {"component": {"api": {"url": "http://x"}}}}),
            ("a stub ConfIT ignores is not checked", with_mock(stub(request={"path": "/orders"})),
             [("WARN", "no mock server runs there")], {"config": INTEGRATION_CONFIG}),
            ("mock with a mock url", with_mock(), []),
        ])

    def test_fixture_files(self):
        body_file = {"TestCase/Response/user.json": '{"id": 1}\n'}
        self.run_table([
            ("bodyFromFile present", edit(drop("api.response.body"), set_in("api.response.bodyFromFile", "user.json")),
             [], {"files": body_file}),
            ("bodyFromFile missing", edit(drop("api.response.body"), set_in("api.response.bodyFromFile", "gone.json")),
             [("ERROR", "'bodyFromFile: gone.json' not found under TestCase/Response/")]),
            ("bodyFromFile without a folder", edit(drop("api.response.body"), set_in("api.response.bodyFromFile", "user.json")),
             [("ERROR", "sets no matching folders entry")], {"config": {"component": {"api": {"url": "http://x"}}}}),
            ("queryFromFile missing", edit(drop("api.request.method"),
                                           set_in("api.request.graphql", {"queryFromFile": "q.graphql"})),
             [("ERROR", "'queryFromFile: q.graphql' not found under TestCase/Request/")]),
        ])

    def test_files_and_discovery(self):
        for mode in MODES:
            # a sibling file in a test folder that is not a test
            self.assert_case(mode, "sibling without api", {"Get_User": valid_test()},
                             [("ERROR", "not a valid test case — missing an 'api' section")],
                             files={"TestCase/other.yaml": yaml_text({"Other": {"note": "x"}})})
            # a suite config with a section and no test files
            self.assert_case(mode, "no tests", None, [("ERROR", "declares a 'component:' section but no test definition files")])
            # a duplicate test name in two files
            self.assert_case(mode, "duplicate name", {"Get_User": valid_test()},
                             [("WARN", "duplicate test name — also defined in tests.yaml: ConfIT runs both")],
                             files={"TestCase/zz.yaml": yaml_text({"Get_User": valid_test()})})
            # ...and an error when both store a variable of one name: the second fails with VariableCollisionException
            extracting = valid_test()
            extracting["api"]["response"]["extract"] = {"uid": "$.body.id"}
            self.assert_case(mode, "duplicate name, same variable", {"Get_User": extracting},
                             [("ERROR", "both store 'uid'")],
                             files={"TestCase/zz.yaml": yaml_text({"Get_User": extracting})})
            # ...but not when one extracts it and the other declares it in vars: ConfIT keeps the two apart
            declaring = valid_test()
            declaring["vars"] = {"uid": 1}
            self.assert_case(mode, "duplicate name, extract and vars", {"Get_User": extracting},
                             [("WARN", "duplicate test name")],
                             files={"TestCase/zz.yaml": yaml_text({"Get_User": declaring})})
            self.assert_case(mode, "duplicate name, same vars", {"Get_User": declaring},
                             [("ERROR", "both store 'uid'")],
                             files={"TestCase/zz.yaml": yaml_text({"Get_User": declaring})})

    def test_a_yaml_file_that_does_not_parse(self):
        broken = "Get_User:\n  api:\n    request: [unterminated\n"
        self.assert_case(BUNDLED, "unparsable yaml, bundled reader", {"Get_User": valid_test()},
                         [("WARN", "the built-in YAML reader could not read this file")],
                         files={"TestCase/broken.yaml": broken})
        if PYYAML in MODES:
            self.assert_case(PYYAML, "unparsable yaml, PyYAML", {"Get_User": valid_test()},
                             [("ERROR", "could not parse this file")], files={"TestCase/broken.yaml": broken})


class MockTests(CheckerCase):
    def test_mock_responses(self):
        self.run_table([
            ("valid fault",        mock_response(fault="emptyResponse", statusCode=None), []),
            ("unknown fault",      mock_response(fault="reset"), [("ERROR", "fault 'reset' is not supported")]),
            ("fault and body",     mock_response(fault="emptyResponse", body={"a": 1}),
                                   [("ERROR", "'fault' cannot be combined with 'body' or 'bodyText'")]),
            ("body and bodyText",  mock_response(body={"a": 1}, bodyText="a"), [("ERROR", "has both 'body' and 'bodyText'")]),
            ("bodyText a number",  mock_response(bodyText=5), [("WARN", "bodyText is not text")]),
            ("delayMs negative",   mock_response(delayMs=-1), [("ERROR", "delayMs must be a whole number, 0 or more")]),
            ("delayMs valid",      mock_response(delayMs=20), []),
            ("contentType and header", mock_response(contentType="text/plain", headers={"Content-Type": "text/plain"}),
                                   [("ERROR", "has both 'contentType' and a Content-Type header")]),
            ("no status code",     with_mock(stub(response={"body": {"a": 1}})),
                                   [("WARN", "a mock response has no 'statusCode' (and no 'fault'): ConfIT does not check it")]),
            ("response and responses", with_mock(stub(responses=[{"statusCode": 200}])),
                                   [("ERROR", "has both 'response' and 'responses'")]),
            ("responses empty",    with_mock({"request": {"method": "GET", "path": "/o"}, "responses": []}),
                                   [("ERROR", "'responses' must be a list with at least one response")]),
            ("responses entry not a mapping", with_mock({"request": {"method": "GET", "path": "/o"}, "responses": [3]}),
                                   [("ERROR", "responses[0] must be a mapping")]),
            ("responses valid",    with_mock({"request": {"method": "GET", "path": "/o"},
                                              "responses": [{"statusCode": 503}, {"statusCode": 200}]}), []),
            ("strict not a boolean", with_mock(stub(), strict="yes"), [("ERROR", "mock.strict must be true or false")]),
            ("strict valid",       with_mock(stub(), strict=True), []),
        ])

    def test_verify(self):
        self.run_table([
            ("no count",           with_mock(stub(verify={"body": {"a": 1}})), [("ERROR", "verify needs 'count'")]),
            ("count with min",     with_mock(stub(verify={"count": 1, "min": 1})),
                                   [("ERROR", "verify 'count' cannot be combined with 'min' or 'max'")]),
            ("count a text",       with_mock(stub(verify={"count": "one"})),
                                   [("ERROR", "verify.count must be a whole number, 0 or more")]),
            ("count negative",     with_mock(stub(verify={"count": -1})),
                                   [("ERROR", "verify.count must be a whole number, 0 or more")]),
            ("min above max",      with_mock(stub(verify={"min": 3, "max": 2})), [("ERROR", "verify.min (3) is larger than verify.max (2)")]),
            ("verify not a mapping", with_mock(stub(verify=3)), [("ERROR", "'verify' must be a mapping")]),
            ("verify headers not a mapping", with_mock(stub(verify={"count": 1, "headers": ["a"]})),
                                   [("ERROR", "verify.headers must be a mapping")]),
            ("verify without a response", with_mock({"request": {"method": "GET", "path": "/o"}, "verify": {"count": 1}}),
                                   [("ERROR", "'verify' needs a 'response' or 'responses' to count calls to")]),
            ("verify valid",       with_mock(stub(verify={"min": 1, "max": 2, "headers": {"X-Id": "1"}})), []),
        ])


class MatcherTests(CheckerCase):
    def test_semantic(self):
        self.run_table([
            ("valid semantic",     matcher(semantic={"id": "isUuid", "n": "hasLength(1, 5)"}), []),
            ("unknown matcher",    matcher(semantic={"id": "isWeird"}), [("ERROR", "'isWeird' is not a built-in matcher")]),
            ("missing parenthesis", matcher(semantic={"id": "hasLength(1"}), [("ERROR", "is missing its closing parenthesis")]),
            ("not a text",         matcher(semantic={"id": 5}), [("ERROR", "matcher.semantic['id'] must be a matcher name")]),
            ("wildcard path",      matcher(semantic={"items__*__id": "isUuid"}), [("ERROR", "wildcards are not supported")]),
        ])

    def test_settings(self):
        self.run_table([
            ("valid settings",     matcher(mode="subset", arrayOrder="any"), []),
            ("mode in capitals",   matcher(mode="Subset"), []),
            ("unknown mode",       matcher(mode="fuzzy"), [("ERROR", "matcher.mode: 'fuzzy' is not one of")]),
            ("unknown arrayOrder", matcher(arrayOrder="shuffled"), [("ERROR", "matcher.arrayOrder: 'shuffled' is not one of")]),
        ])

    def test_ignore_and_pattern(self):
        self.run_table([
            ("star as last segment in ignore",  matcher(ignore=["items__*"]), [("ERROR", "matcher.ignore['items__*']: '*' cannot be the final segment")]),
            ("star as last segment in pattern", matcher(pattern={"items__*": "x"}), [("ERROR", "matcher.pattern['items__*']")]),
            ("star in the middle",              matcher(ignore=["items__*__id"]), []),
        ])

    def test_header_rules(self):
        self.run_table([
            ("unknown header rule", matcher(headers={"ignore": {"X": "y"}}), [("ERROR", "matcher.headers.ignore is not a header rule")]),
            ("bad header pattern",  matcher(headers={"pattern": {"X-Id": "("}}), [("ERROR", "matcher.headers.pattern['X-Id']: '(' is not a valid regular expression")]),
            ("header semantic unknown", matcher(headers={"semantic": {"X-Id": "isWeird"}}), [("ERROR", "matcher.headers.semantic['X-Id']: 'isWeird'")]),
            ("header semantic paren", matcher(headers={"semantic": {"X-Id": "hasLength(1"}}), [("ERROR", "missing its closing parenthesis")]),
            ("header semantic a number", matcher(headers={"semantic": {"X-Id": 5}}), [("ERROR", "must be a matcher name")]),
            ("headers not a mapping", matcher(headers=["x"]), [("ERROR", "matcher.headers must be a mapping")]),
            ("valid header rules",  matcher(headers={"pattern": {"X-Id": "^[0-9]+$"}, "semantic": {"Date": "isNotEmpty"}}), []),
        ])


class AssertionTests(CheckerCase):
    def test_entries(self):
        self.run_table([
            ("valid entry",        assertion(gt=0), []),
            ("not a list",         matcher(**{"assert": {"path": "$.body.id", "gt": 0}}), [("ERROR", "matcher.assert must be a list of entries")]),
            ("entry not a mapping", matcher(**{"assert": [3]}), [("ERROR", "matcher.assert[0] must be a mapping")]),
            ("path without $",     matcher(**{"assert": [{"path": "body.id", "gt": 0}]}), [("ERROR", "path must be a JSONPath starting with $")]),
            ("path outside the document", matcher(**{"assert": [{"path": "$.other", "gt": 0}]}), [("WARN", "starts outside the response document")]),
            ("each not a boolean", assertion(gt=0, each="yes"), [("ERROR", "each must be true or false")]),
            ("no operator",        matcher(**{"assert": [{"path": "$.body.id"}]}), [("ERROR", "matcher.assert[0] has no operator")]),
            ("unknown operator",   assertion(bigger=0), [("ERROR", "'bigger' is not an assertion operator")]),
        ])

    def test_operands(self):
        self.run_table([
            ("gt a text",          assertion(gt="many"), [("ERROR", "matcher.assert[0].gt takes a number")]),
            ("count negative",     assertion(count=-1), [("ERROR", "takes a whole number of zero or more")]),
            ("exists a text",      assertion(exists="yes"), [("ERROR", "takes true or false")]),
            ("in not a list",      assertion(**{"in": 3}), [("ERROR", "takes a list")]),
            ("startsWith a number", assertion(startsWith=3), [("ERROR", "takes text")]),
            ("matches invalid",    assertion(matches="("), [("ERROR", "'(' is not a valid regular expression")]),
            ("matches a .NET group", assertion(matches="(?<id>[0-9]+)"), [("WARN", "Python cannot read")]),
            ("operand is a variable", edit(assertion(gt="{{limit}}"), set_in("vars", {"limit": 0})), []),
        ])


class DependsAndVariablesTests(CheckerCase):
    def two(self, second, first=None):
        return {"First": first or valid_test(), "Second": second}

    def test_depends(self):
        def with_depends(value):
            test = valid_test()
            test["depends"] = value
            return test
        self.run_table([
            ("valid depends",      self.two(with_depends(["First"])), []),
            ("depends a text",     self.two(with_depends("First")), [("ERROR", "depends must be a list")]),
            ("unknown prerequisite", self.two(with_depends(["Nobody"])), [("ERROR", "no test with that name in this file")]),
            ("prerequisite later", {"First": with_depends(["Second"]), "Second": valid_test()}, [("ERROR", "is defined later in the file")]),
        ])

    def test_variables(self):
        def extracting(name):
            test = valid_test()
            test["api"]["response"]["extract"] = {name: "$.body.id"}
            return test

        def using(variable):
            test = valid_test()
            test["api"]["request"]["path"] = "/users/{{%s}}" % variable
            return test

        def with_vars(value):
            test = valid_test()
            test["vars"] = value
            return test

        self.run_table([
            ("extracted before use", self.two(using("uid"), extracting("uid")), []),
            ("never extracted",      {"First": using("uid")}, [("ERROR", "{{uid}} is never extracted by any test")]),
            ("extracted later",      {"First": using("uid"), "Second": extracting("uid")}, [("ERROR", "which runs later")]),
            ("ambiguous",            {"A": extracting("uid"), "B": extracting("uid"), "C": using("uid")}, [("ERROR", "ambiguous")]),
            ("a second one only later", {"A": extracting("uid"), "B": using("uid"), "C": extracting("uid")}, []),
            ("qualified, valid",     {"A": extracting("uid"), "B": using("A.uid")}, []),
            ("qualified, missing",   {"A": valid_test(), "B": using("A.uid")}, [("ERROR", "test 'A' neither extracts nor declares 'uid'")]),
            ("qualified, later",     {"A": using("B.uid"), "B": extracting("uid")}, [("ERROR", "defined by a test that runs later")]),
            ("own var",              {"A": dict(using("uid"), vars={"uid": 7})}, []),
            ("var and extract clash", {"A": dict(extracting("uid"), vars={"uid": 7})}, [("ERROR", "var 'uid' is also extracted by this test")]),
            ("vars not a mapping",   {"A": with_vars(["x"])}, [("ERROR", "'vars' must be a mapping")]),
            ("known generator",      {"A": using("$uuid")}, []),
            ("unknown generator",    {"A": using("$nope")}, [("ERROR", "{{$nope}} — unknown generator")]),
        ])


class TeardownAndHooksTests(CheckerCase):
    def test_teardown_steps_need_no_tags(self):
        steps = valid_test()
        del steps["tags"]
        self.run_table([("teardown without tags", {"First": valid_test(), "teardown": {"Cleanup": steps}}, [])])


# ------------------------------------------------------------------------------------------ YAML reading

RAW_TEST = """Get_User:
  tags:
    - smoke
  api:
    request:
      method: GET
      path: /a
    response:
      statusCode: 200
      body:
%s
"""


class YamlReadingTests(CheckerCase):
    """Both readers give a scalar the value ConfIT's YamlConverter gives it, and refuse what ConfIT refuses."""

    SCALARS = [
        ("yes", "yes"), ("no", "no"), ("on", "on"), ("off", "off"), ("y", "y"),
        ("true", True), ("True", True), ("TRUE", True), ("tRue", "tRue"), ("false", False), ("FALSE", False),
        ("~", None), ("null", None), ("Null", None), ("NULL", None), ("", None),
        ("0", 0), ("-0", 0), ("+1", 1), ("42", 42), ("-7", -7), ("007", 7), ("010", 8), ("0123", 83),
        ("1e3", 1000.0), ("1E-3", 0.001), (".5", 0.5), ("5.", 5.0), ("-.5", -0.5), ("1.0", 1.0), ("+.5", 0.5),
        ("9223372036854775807", 9223372036854775807), ("9223372036854775808", 9.223372036854776e18),
        ("2024-01-02", "2024-01-02"), ("2024-01-02T03:04:05Z", "2024-01-02T03:04:05Z"), ("12:30:45", "12:30:45"),
        ("0x1F", "0x1F"), ("0o17", "0o17"), ("0b11", "0b11"), ("1_000", "1_000"), ("1,000", "1,000"),
        ("1.2.3", "1.2.3"), (".inf", ".inf"), (".nan", ".nan"), ("1 2", "1 2"), ("<<", "<<"), ("=", "="),
        ("'5'", "5"), ('"5"', "5"), ("'true'", "true"), ("'it''s'", "it's"), ('"a\\tb\\u00e9\\x41"', "a\tb\u00e9A"),
        ("a #b", "a"), ("a#b", "a#b"), ("http://x:1/a?b=c#d", "http://x:1/a?b=c#d"),
        ("^[a-z]+$", "^[a-z]+$"), ("\\d+", "\\d+"), ("'a\\d'", "a\\d"), ('"a\\\\d"', "a\\d"), ("/users/{{id}}", "/users/{{id}}"),
        ("[1, two, 3.0, true, null]", [1, "two", 3.0, True, None]), ("{a: 1, b: yes}", {"a": 1, "b": "yes"}),
    ]

    REFUSED = [
        '"\\d+"', "@x", "`x`", "%x", "a: b", "a:", "NaN", "-Infinity", "infinity", "08", "0128", "|x", ">x",
        "[1,,2]", "!custom x", '"a" b', "*unknown",
    ]

    def test_scalars_have_the_value_ConfIT_gives_them(self):
        for mode in MODES:
            for text, expected in self.SCALARS:
                with self.subTest(mode=mode, scalar=text):
                    value = load("k: %s\nz: 1\n" % text, mode)["k"]
                    self.assertEqual(expected, value)
                    self.assertIs(type(expected), type(value))

    def test_scalars_in_a_list_have_the_same_values(self):
        for mode in MODES:
            for text, expected in self.SCALARS[:60]:
                with self.subTest(mode=mode, scalar=text):
                    self.assertEqual(expected, load("k:\n  - %s\n  - 1\n" % text, mode)["k"][0])

    def test_text_ConfIT_refuses_is_refused(self):
        for mode in MODES:
            for text in self.REFUSED:
                with self.subTest(mode=mode, scalar=text):
                    with self.assertRaises(Exception) as caught:
                        load("k: %s\nz: 1\n" % text, mode)
                    if mode == BUNDLED:
                        self.assertTrue(getattr(caught.exception, "invalid", False), "%s" % caught.exception)

    def test_a_tab_as_indentation_is_refused(self):
        for mode in MODES:
            with self.subTest(mode=mode), self.assertRaises(Exception) as caught:
                load("a:\n\tb: 1\n", mode)
            if mode == BUNDLED:
                self.assertTrue(caught.exception.invalid)

    def test_a_merge_key_is_a_plain_key(self):
        text = "base: &b\n  a: 1\nother:\n  <<: *b\n  c: 2\n"
        for mode in MODES:
            with self.subTest(mode=mode):
                self.assertEqual({"base": {"a": 1}, "other": {"<<": {"a": 1}, "c": 2}}, load(text, mode))

    def test_a_key_written_twice_is_noted_and_the_last_wins(self):
        for mode in MODES:
            with self.subTest(mode=mode):
                notes = []
                data = load("a: 1\nm:\n  x: 1\n  y: 2\n  x: 3\n", mode, notes)
                self.assertEqual({"a": 1, "m": {"x": 3, "y": 2}}, data)
                self.assertEqual(1, len(notes))
                self.assertIn("key 'x' is written twice in one mapping (line 5)", notes[0])

    def test_findings_for_what_the_readers_cannot_or_must_not_read(self):
        twice = RAW_TEST % "        id: 1\n        id: 2"
        bad_escape = RAW_TEST % '        id: "\\d+"'
        limit = RAW_TEST.replace("      body:\n%s\n", "      bodyText: |2\n         text\n")
        suite_ok = COMPONENT_CONFIG
        self.run_table([
            ("a key written twice in a test", None, [("WARN", "key 'id' is written twice in one mapping (line 12)")],
             {"files": {"TestCase/raw.yaml": twice}}),
            ("a bad escape is an error in both modes", {"Other_Test": valid_test()}, [("ERROR", "could not parse this file")],
             {"files": {"TestCase/raw.yaml": bad_escape}}),
            ("broken JSON is an error", {"Other_Test": valid_test()}, [("ERROR", "could not parse this file")],
             {"files": {"TestCase/raw.json": '{ "Get_User": { "api": '}}),
            ("a reader limit is a warning without PyYAML", {"Other_Test": valid_test()},
             {BUNDLED: [("WARN", "the built-in YAML reader could not read this file")], PYYAML: []},
             {"files": {"TestCase/raw.yaml": limit}}),
            ("suite.config.yaml with a bad escape", {"Get_User": valid_test()}, [("ERROR", "suite.config.yaml could not be read")],
             {"config": 'component:\n  api:\n    url: "\\d"\n'}),
            ("suite.config.yaml with a key twice", {"Get_User": valid_test()}, [("WARN", "key 'url' is written twice")],
             {"config": "component:\n  api:\n    url: http://x\n    url: http://y\n"}),
            ("suite.config.yaml a reader limit", {"Get_User": dict(valid_test(), tags=["smoke"])},
             {BUNDLED: [("WARN", "the built-in YAML reader could not read suite.config.yaml")], PYYAML: []},
             {"config": "component:\n  api:\n    url: http://x\n  startup:\n    settings: |2\n       text\n"}),
        ])

    def test_a_text_only_pyyaml_refuses_is_read_by_the_small_reader(self):
        # PyYAML refuses each of these and ConfIT's reader (YamlDotNet) reads them: no finding, in either mode
        def test_with(request, response="    response: { statusCode: 200, body: {} }"):
            return "Get_User:\n  tags: [smoke]\n  api:\n%s\n%s\n" % (request, response)

        question_mark = test_with("    request: { method: GET, path: /x?page=2 }")
        tab_before_comment = test_with("    request: { method: GET, path: /x }\t# comment")
        tab_after_colon = test_with("    request: { method: GET, path: /x }", "    response:\t{ statusCode: 200, body: {} }")
        both_a_tab_and_a_bad_escape = test_with('    request: { method: GET, path: "\\d" }', "    response:\t{ statusCode: 200, body: {} }")
        not_readable_by_either = test_with("    request: { method: GET, path: /x }",
                                           "    response:\t{ statusCode: 200, body: {} }\n  note: |2\n     text")
        self.run_table([
            ("a ? in a flow mapping", {"Other_Test": valid_test()}, [], {"files": {"TestCase/raw.yaml": question_mark}}),
            ("a tab before a comment", {"Other_Test": valid_test()}, [], {"files": {"TestCase/raw.yaml": tab_before_comment}}),
            ("a tab after a colon", {"Other_Test": valid_test()}, [], {"files": {"TestCase/raw.yaml": tab_after_colon}}),
            ("a ? in suite.config.yaml", {"Get_User": valid_test()}, [],
             {"config": "component:\n  api: { url: http://localhost:5000/x?a=1 }\n"}),
            ("a tab in suite.config.yaml", {"Get_User": valid_test()}, [],
             {"config": "component:\n  api:\t{ url: http://localhost:5000 }\n"}),
            ("a real error beside a tab is still an error", {"Other_Test": valid_test()},
             [("ERROR", "could not parse this file")], {"files": {"TestCase/raw.yaml": both_a_tab_and_a_bad_escape}}),
            ("neither reader can read it, and PyYAML's complaint is a tab", {"Other_Test": valid_test()},
             {BUNDLED: [("WARN", "the built-in YAML reader could not read this file")],
              PYYAML: [("WARN", "this file could not be read (PyYAML and the built-in reader cannot read it")]},
             {"files": {"TestCase/raw.yaml": not_readable_by_either}}),
        ])


# --------------------------------------------------------------------------- what the library reads, and how


def rename(path, new_key):
    """An edit of a valid test: the key at the dotted path is written as `new_key`, in the same place."""
    def mutate(test):
        node = test
        keys = path.split(".")
        for key in keys[:-1]:
            node = node[key]
        items = [(new_key if key == keys[-1] else key, value) for key, value in node.items()]
        node.clear()
        node.update(items)
    return mutate


def with_stub_request(**request):
    return with_mock({"request": request, "response": {"statusCode": 200}})


def without_an_answer(**request):
    return with_mock({"request": request})


class CaseTests(CheckerCase):
    """Case is folded where ConfIT folds it (a key bound to a model property, the HTTP method, mode / arrayOrder and
    fault names) and nowhere else: a spelling ConfIT does not see must not pass here."""

    def test_keys_bound_to_the_model_ignore_case(self):
        self.run_table([
            ("StatusCode",        rename("api.response.statusCode", "StatusCode"), []),
            ("Tags",              rename("tags", "Tags"), []),
            ("Method and Path",   edit(rename("api.request.method", "Method"), rename("api.request.path", "Path")), []),
            ("Matcher, Mode",     edit(matcher(Mode="subset"), rename("api.response.matcher.Mode", "MODE")), []),
            ("an assert entry",   matcher(**{"assert": [{"Path": "$.body.id", "Each": True, "gt": 0}]}), []),
            ("a mock stub",       with_mock({"Request": {"Method": "get", "Path": "/o"}, "Response": {"StatusCode": 200}}), []),
        ])

    def test_keys_read_by_hand_are_case_sensitive(self):
        # TestCaseResolver reads api, api.request and api.response with case, so ConfIT rejects these spellings
        self.run_table([
            ("Api",               None, [("ERROR", "not a valid test case — missing an 'api' section")],
             {"files": {"TestCase/other.yaml": yaml_text({"Other": {"Api": valid_test()["api"]}}),
                        "TestCase/tests.yaml": yaml_text({"Get_User": valid_test()})}}),
            ("Request",           rename("api.request", "Request"), [("ERROR", "api.request is missing")]),
            ("Response",          rename("api.response", "Response"), [("ERROR", "api.response is missing")]),
        ])

    def test_depends_is_checked_as_ConfIT_checks_it(self):
        # DependencyValidator reads `depends` with case: a `Depends` ConfIT binds but does not check at load
        unknown = valid_test()
        unknown["Depends"] = ["Nobody"]
        self.run_table([("Depends", {"First": valid_test(), "Second": unknown}, [])])

    def test_a_name_ConfIT_compares_with_case_is_not_folded(self):
        self.run_table([
            ("semantic matcher",  matcher(semantic={"id": "isuuid"}), [("ERROR", "'isuuid' is not a built-in matcher")]),
            ("assert operator",   assertion(GT=0), [("ERROR", "'GT' is not an assertion operator")]),
            ("generator",         set_in("api.request.path", "/u/{{$UUID}}"), [("ERROR", "{{$UUID}} — unknown generator")]),
        ])

    def test_method_mode_and_fault_names(self):
        self.run_table([
            ("method in lower case", set_in("api.request.method", "get"), []),
            ("method with a space", set_in("api.request.method", " GET"), [("ERROR", "' GET' is not supported")]),
            ("method TRACE",        set_in("api.request.method", "TRACE"),
             [("ERROR", "api.request.method: 'TRACE' is not supported; use GET, PUT, PATCH, POST or DELETE")]),
            ("method HEAD on graphql", edit(set_in("api.request.method", "HEAD"), set_in("api.request.graphql", {"query": "{a}"})),
             [("ERROR", "'HEAD' is not supported")]),
            ("method from a variable", edit(set_in("api.request.method", "{{verb}}"), set_in("vars", {"verb": "GET"})), []),
            ("mode trimmed",        matcher(mode=" Subset "), []),
            ("fault in other case", mock_response(fault=" EmptyResponse ", statusCode=None), []),
        ])


class StubRequestTests(CheckerCase):
    """MockInteractionRules.Validate: what a stub's request must say, and when a method is looked at."""

    def test_stub_requests(self):
        self.run_table([
            ("method TRACE, answered", with_stub_request(method="TRACE", path="/o"),
             [("ERROR", "mock.interactions[0].request.method: 'TRACE' is not supported")]),
            ("method TRACE, no answer", without_an_answer(method="TRACE", path="/o"), []),
            ("no method, no answer", without_an_answer(path="/o"),
             [("ERROR", "mock.interactions[0]: request.method is missing; use GET, PUT, PATCH, POST or DELETE")]),
            ("no path, no answer",  without_an_answer(method="GET"),
             [("ERROR", "mock.interactions[0]: request.path is missing; a stub matches a path")]),
            ("no method, answered", with_stub_request(path="/o"), [("ERROR", "request.method is missing")]),
            ("graphql needs no method", with_stub_request(path="/g", graphql={"query": "{a}"}), []),
            ("no request at all",   with_mock({"response": {"statusCode": 200}}), []),
            ("a valid stub",        with_stub_request(method="delete", path="/o"), []),
        ])


class PatternTests(CheckerCase):
    def test_patterns(self):
        self.run_table([
            ("invalid pattern",    matcher(pattern={"id": "("}), [("ERROR", "matcher.pattern['id']: '(' is not a valid regular expression")]),
            ("valid pattern",      matcher(pattern={"id": "^[0-9]+$"}), []),
            ("empty pattern",      matcher(pattern={"id": ""}), []),
            ("pattern with a variable", edit(matcher(pattern={"id": "^{{prefix}}("}), set_in("vars", {"prefix": "x"})),
             [("WARN", "is not a valid regular expression as written")]),
            ("pattern with a .NET group", matcher(pattern={"id": "(?<n>[0-9]+)"}), [("WARN", "Python cannot read")]),
            ("matches with a variable", edit(assertion(matches="^({{prefix}}"), set_in("vars", {"prefix": "x"})), [("WARN", "is not a valid regular expression as written")]),
        ])


class FormerFalseErrorTests(CheckerCase):
    """Two things the checker used to call an error that ConfIT accepts."""

    def test_digit_segment_and_several_values(self):
        self.run_table([
            ("a digit segment, an object key", matcher(semantic={"errors__404": "isNotEmpty"}),
             [("WARN", "a digit segment is read as an object key (an array element is written items[0])")]),
            ("items[0] as written", matcher(semantic={"items[0]__id": "isUuid"}), []),
            ("[*] without each",    matcher(**{"assert": [{"path": "$.body.items[*].id", "gt": 0}]}),
             [("WARN", "can select several values — when it does, the test fails unless 'each: true' is set")]),
            ("[*] with each",       matcher(**{"assert": [{"path": "$.body.items[*].id", "each": True, "gt": 0}]}), []),
            ("[*] with exists only", matcher(**{"assert": [{"path": "$.body.items[*].id", "exists": True}]}), []),
        ])


class UnknownKeyTests(CheckerCase):
    """A key no model class has is a warning with the nearest name; free-form maps are not looked into."""

    def test_unknown_keys(self):
        self.run_table([
            ("a near miss",       matcher(ignores=["a"]),
             [("WARN", "unknown key 'ignores' under api.response.matcher — ConfIT does not read it (did you mean 'ignore'?)")]),
            ("under the test",    set_in("description", "x"),
             [("WARN", "unknown key 'description' under the test — ConfIT does not read it (it knows ")]),
            ("under a stub",      with_mock(stub(verfy={"count": 1})), [("WARN", "unknown key 'verfy' under mock.interactions[0]")]),
            ("a reserved name",   set_in("$hook", True), []),
            ("assert operators",  assertion(gt=0, startsWith="a", bigger=1), [("ERROR", "'bigger' is not an assertion operator")]),
            ("free-form maps",    edit(set_in("api.request.headers", {"X-Any": "1"}), set_in("api.request.params", {"q": "1"}),
                                       set_in("api.request.body", {"anything": 1}), set_in("api.response.body", {"anything": 2}),
                                       set_in("api.response.extract", {"anything": "$.body.id"}),
                                       set_in("vars", {"anyVar": 1}),
                                       set_in("api.response.matcher", {"pattern": {"anything": "x"},
                                                                       "semantic": {"anything": "isNotEmpty"},
                                                                       "headers": {"pattern": {"X-Any": "x"}}})), []),
        ])

    def test_unknown_keys_of_suite_config(self):
        self.run_table([
            ("a near miss",       valid_test_file(), [("WARN", "unknown key 'filtr' under component — ConfIT does not read it (did you mean 'filter'?)")],
             {"config": {"component": dict(COMPONENT_CONFIG["component"], filtr={"strategy": "tags"})}}),
            ("free-form names",   valid_test_file(), [],
             {"config": {"component": dict(COMPONENT_CONFIG["component"], startup={"env": {"ANY_NAME": "1"}})}}),
            ("environment names", valid_test_file(), [],
             {"config": {"integration": {"default": "any-name", "any-name": {"api": {"url": "http://x"}}}}}),
        ])


class LibrarySourceTests(unittest.TestCase):
    """The names come from the library's source: absent source means the check is left out, a source that is there and
    yields no names is an error."""

    def run_against(self, files):
        library = tempfile.mkdtemp(prefix="confit-tools-test-library-")
        suite = Suite({"Get_User": dict(valid_test(), description="x", api=dict(
            valid_test()["api"], request={"method": "TRACE", "path": "/a"}))})
        try:
            for relative, text in files.items():
                path = os.path.join(library, relative)
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "w", encoding="utf-8") as handle:
                    handle.write(text)
            with mock.patch.object(CHECK, "LIBRARY_ROOT", library):
                return run_checker(suite.directory, MODES[0]), library
        finally:
            suite.remove()
            shutil.rmtree(library, ignore_errors=True)

    def test_a_source_is_read_once_however_many_tests_use_it(self):
        two_tests = {"First": valid_test(), "Second": valid_test()}
        for test in two_tests.values():
            test["api"]["response"]["matcher"] = {"assert": [{"path": "$.body.id", "gt": 0}]}
        suite = Suite(two_tests)
        reads = []
        original = CHECK.read_text

        def counting(path, errors="strict"):
            reads.append(os.path.basename(path))
            return original(path, errors)

        try:
            CHECK._READ.clear()
            with mock.patch.object(CHECK, "read_text", counting):
                code, _, output = run_checker(suite.directory, MODES[0])
        finally:
            suite.remove()
        self.assertEqual(0, code, output)
        self.assertEqual(1, reads.count("AssertionOperators.cs"), reads)
        self.assertEqual(1, reads.count("RequestMethod.cs"), reads)

    def test_no_source_leaves_the_checks_out(self):
        (code, findings, output), _ = self.run_against({})
        self.assertEqual((0, []), (code, findings), output)

    def test_a_source_with_no_names_is_an_error(self):
        sources = {
            "src/ConfIT/Runner/RequestMethod.cs": "internal static class RequestMethod { }",
            "src/ConfIT/Model/TestCase.cs": "public class Other { public int X { get; set; } }",
        }
        (code, findings, output), library = self.run_against(sources)
        self.assertEqual(1, code, output)
        self.assertIn(("ERROR", "no names could be read from this file"), [(level, text[:len("no names could be read from this file")])
                                                                          for level, text in findings], output)
        self.assertIn(os.path.join("src", "ConfIT", "Runner", "RequestMethod.cs"), output)


# ----------------------------------------------------------------------------------- the example suites


class ExampleSuiteTests(unittest.TestCase):
    """The three example suites are valid: no error, and no warning other than the one they carry today. A warning
    a later rule adds would not show in `make skills`, which prints its log only on failure."""

    KNOWN_WARNING = "api.response has no 'body'"

    def test_no_errors_and_no_new_warning(self):
        for mode in MODES:
            for suite in EXAMPLES:
                directory = os.path.join(ROOT, suite)
                if not os.path.isdir(directory):
                    continue
                with self.subTest(mode=mode, suite=suite):
                    code, findings, output = run_checker(directory, mode)
                    self.assertEqual(0, code, output)
                    unexpected = [(level, text) for level, text in findings if self.KNOWN_WARNING not in text]
                    self.assertEqual([], unexpected, output)


# ------------------------------------------------------------------------------------- verify-suite.sh


GOOD_CSPROJ = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="ConfIT" Version="1.0.0" />
    <PackageReference Include="xunit" Version="2.9.0" />
  </ItemGroup>
</Project>
"""

GOOD_CONFIG = """component:
  api:
    url: http://localhost:5000
  startup:
    mode: command
    command: dotnet run
    readiness:
      port: 5000
    stopCommand: ./stop.sh
"""

GOOD_FIXTURE = """public class Fixture : IDisposable
{
    private readonly BootstrappedSuite _suite = SuiteBootstrapper.ForCommand(null);
    public TestSuiteContext Context => _suite.Context;
    public void Dispose() => _suite.Dispose();
}
public class Logger : ITestOutputLogger { public void Log(string message) { } }
"""

GOOD_TESTS = """public class UserTests : BaseTest, IClassFixture<Fixture>
{
    public static IEnumerable<object[]> Tests() => TestReader.GetTestsForAFolder("TestCase");
    [Theory, MemberData(nameof(Tests))]
    public Task Run(string name, JToken test, string file) => Execute(name, test, file);
}
"""


def good_project():
    return {"Suite.csproj": GOOD_CSPROJ, "suite.config.yaml": GOOD_CONFIG, "Fixture.cs": GOOD_FIXTURE,
            "UserTests.cs": GOOD_TESTS, "TestCase/users.yaml": "Get_User:\n  api: {}\n"}


def run_verifier(files):
    directory = tempfile.mkdtemp(prefix="confit-verify-test-")
    try:
        for name, content in files.items():
            path = os.path.join(directory, name)
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8") as handle:
                handle.write(content)
        done = subprocess.run(["bash", VERIFIER, directory], capture_output=True, text=True, timeout=120)
        return done.returncode, done.stdout + done.stderr
    finally:
        shutil.rmtree(directory, ignore_errors=True)


class VerifySuiteTests(unittest.TestCase):
    @staticmethod
    def broken(changes):
        """The good project with these files replaced, or removed when the content is None."""
        files = dict(good_project())
        for name, content in changes.items():
            if content is None:
                files.pop(name, None)
            else:
                files[name] = content
        return files

    def assert_error(self, files, text):
        code, output = run_verifier(files)
        self.assertEqual(1, code, output)
        self.assertRegex(output, r"ERROR\s+.*" + re.escape(text), output)

    def test_a_valid_project_has_no_error(self):
        code, output = run_verifier(good_project())
        self.assertEqual(0, code, output)
        self.assertNotIn("ERROR", output)

    def test_each_wiring_fault_is_an_error(self):
        faults = [
            ("no ConfIT reference",  {"Suite.csproj": GOOD_CSPROJ.replace('<PackageReference Include="ConfIT" Version="1.0.0" />', "")},
             "no ConfIT reference"),
            ("target framework ConfIT does not ship",
             {"Suite.csproj": GOOD_CSPROJ.replace("net10.0", "net6.0")}, "target framework 'net6.0'"),
            ("no suite.config.yaml", {"suite.config.yaml": None}, "suite.config.yaml not found"),
            ("neither section",      {"suite.config.yaml": "other:\n  api:\n    url: http://x\n"},
             "neither a 'component:' nor an 'integration:' section"),
            ("no api.url",           {"suite.config.yaml": GOOD_CONFIG.replace("    url: http://localhost:5000\n", "    x: 1\n")},
             "no 'api.url'"),
            ("unknown startup mode", {"suite.config.yaml": GOOD_CONFIG.replace("mode: command", "mode: docker")},
             "unknown startup mode 'docker'"),
            ("command mode without readiness",
             {"suite.config.yaml": GOOD_CONFIG.replace("    readiness:\n      port: 5000\n", "")},
             "there is no 'readiness:' block"),
            ("readiness with port and url",
             {"suite.config.yaml": GOOD_CONFIG.replace("      port: 5000\n", "      port: 5000\n      url: http://x\n")},
             "readiness: needs exactly one of 'port' or 'url'"),
            ("in-process without settings",
             {"suite.config.yaml": GOOD_CONFIG.replace("mode: command", "mode: in-process")},
             "mode is in-process but 'startup.settings' is not set"),
            ("fixture does not dispose", {"Fixture.cs": GOOD_FIXTURE.replace(" : IDisposable", "").replace(
                 "    public void Dispose() => _suite.Dispose();\n", "")},
             "the fixture never disposes the suite"),
            ("fixture calls the wrong factory", {"Fixture.cs": GOOD_FIXTURE.replace("ForCommand", "ForIntegration")},
             "config declares a 'component:' section but the fixture calls ForIntegration"),
            ("no fixture",           {"Fixture.cs": None}, "no fixture found"),
            ("no BaseTest subclass", {"UserTests.cs": GOOD_TESTS.replace("BaseTest, ", "")}, "no class deriving from BaseTest"),
            ("no MemberData",        {"UserTests.cs": GOOD_TESTS.replace("MemberData(nameof(Tests))", "InlineData")}, "no [MemberData]"),
            ("no reader call",       {"UserTests.cs": GOOD_TESTS.replace("TestReader.GetTestsForAFolder", "Other.Read")},
             "no TestReader.GetTestsForAFolder"),
            ("test folder without tests", {"TestCase/users.yaml": None, "TestCase/readme.txt": "x"},
             "TestCase/ contains no .yaml / .yml / .json files"),
            ("no test folder",       {"TestCase/users.yaml": None}, "no test folder found"),
        ]
        for name, changes, text in faults:
            with self.subTest(fault=name):
                self.assert_error(self.broken(changes), text)

    def test_files_that_never_reach_the_output_are_errors(self):
        no_targets = GOOD_CSPROJ.replace("</PropertyGroup>", "<ConfITCopyTestFiles>false</ConfITCopyTestFiles></PropertyGroup>")
        self.assert_error(self.broken({"Suite.csproj": no_targets}), "suite.config.yaml")
        self.assert_error(self.broken({"Suite.csproj": no_targets}), "TestCase/users.yaml is not registered")


if __name__ == "__main__":
    unittest.main(verbosity=1)
