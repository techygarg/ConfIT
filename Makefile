# ConfIT — local build and test
# Needs a .NET 10 SDK (src/global.json pins 10.0.100; it applies inside src/, not here, where make runs) and the
# .NET 9 runtime as well: the unit tests run on net9.0 and net10.0. Uses ~/.dotnet/dotnet if available.

DOTNET     := $(shell [ -x "$(HOME)/.dotnet/dotnet" ] && echo "$(HOME)/.dotnet/dotnet" || echo "dotnet")
BUILD_OPTS := --configuration Release --verbosity quiet -nologo -p:WarningLevel=0 -p:NoWarn=NU1510
# The library is built with its warnings on, and a new one fails the build, except the NuGet advisories (NU1901 to
# NU1904): one published tomorrow must not break a build. A global NoWarn replaces ConfIT.csproj's own, so its CS1591
# and CS1573 are named here again; `;` is %3B on the command line.
LIB_OPTS   := --configuration Release --verbosity quiet -nologo -p:TreatWarningsAsErrors=true \
              -p:WarningsNotAsErrors=NU1901%3BNU1902%3BNU1903%3BNU1904 -p:NoWarn=NU1510%3BCS1591%3BCS1573
TEST_OPTS  ?= --logger "console;verbosity=minimal" -nologo -p:WarningLevel=0 -p:NoWarn=NU1510
API_PORT  := 5170
SVC_PORT  := 9999
API_DIR   := example/User.Api
SVC_DIR   := example/JustAnotherService
WAIT_SECS := 30
DB        := $(API_DIR)/User.db
# The AppLauncher suite starts the service with the `dotnet` on PATH (`dotnet run --no-build`), so the build must use
# that one too: when DOTNET is a path, its folder goes first on PATH for the build and the test of that target.
ON_PATH   := $(if $(findstring /,$(DOTNET)),PATH="$(patsubst %/,%,$(dir $(DOTNET))):$$PATH" ,)
# The maintainer skills' checkers (docs, example coverage). tools/ holds only what users and CI run.
MAINTAINER_TOOLS := .claude/skills/tools

.PHONY: default help build unit component component.applauncher test integration services-start services-stop tools.check skills docs.check examples.check capabilities website.check pack.check ci clean

default: build test

# ── Help ────────────────────────────────────────────────────────────────────────
help: ## Show available targets
	@grep -E '^[a-zA-Z_.-]+:.*## ' $(MAKEFILE_LIST) \
	  | sort \
	  | awk 'BEGIN {FS=":.*## "} {name[NR]=$$1; text[NR]=$$2; if (length($$1) > width) width = length($$1)} \
	         END {for (i = 1; i <= NR; i++) printf "  \033[36m%-" width "s\033[0m %s\n", name[i], text[i]}'

# ── Build ───────────────────────────────────────────────────────────────────────
build: ## Build the library (a warning fails it) and all example projects
	@echo "Building library..."
	@$(DOTNET) build src/ConfIT/ConfIT.csproj $(LIB_OPTS)
	@$(DOTNET) build src/ConfIT.slnx $(BUILD_OPTS)
	@echo "Building examples..."
	@$(DOTNET) build example/User.sln  $(BUILD_OPTS)
	@echo "  ✓ Built"

# ── Tests ───────────────────────────────────────────────────────────────────────
unit: ## Run unit tests
	@$(DOTNET) test test/ConfIT.UnitTest/ConfIT.UnitTest.csproj \
	  --configuration Release $(TEST_OPTS)

component: ## Run component tests (in-process, no live services needed)
	@$(DOTNET) test example/User.ComponentTests $(TEST_OPTS)

component.applauncher: ## Run AppLauncher component tests (starts User.Api as a real process on port 5170)
	@lsof -ti :$(API_PORT) -sTCP:LISTEN 2>/dev/null | xargs kill -9 2>/dev/null || true
	@$(ON_PATH)$(DOTNET) build $(API_DIR) --verbosity quiet -nologo
	@$(ON_PATH)$(DOTNET) test example/User.ComponentTests.AppLauncher $(TEST_OPTS)

test: unit component ## Run unit + component tests (default test suite, no live services)

integration: services-start ## Run integration tests, then rerun the 'rerunnable' ones (handles full service lifecycle)
	@export CONFIT_RUN_ID=integration-$$(date +%s); \
	 $(DOTNET) test example/User.IntegrationTests $(TEST_OPTS); \
	 EXIT=$$?; \
	 if [ $$EXIT -eq 0 ]; then \
	   echo "Rerun pass: tests tagged 'rerunnable' against the same running services (no database wipe)"; \
	   TEST_TAGS=rerunnable $(DOTNET) test example/User.IntegrationTests --no-build $(TEST_OPTS); \
	   EXIT=$$?; \
	 fi; \
	 $(MAKE) -s services-stop; exit $$EXIT

# ── Service lifecycle ───────────────────────────────────────────────────────────
# Each service writes to a log in a temporary folder. When the wait ends without both ports (or a service exits), the end
# of each log is printed and what was started is stopped: the process ids are kept, because a service that never opened
# its port is not found by port, and `dotnet run` starts the service as a child that has to go with it. The folder is
# deleted once both services are up.
services-start: services-stop ## Wipe DB, start services, block until both ports are ready
	@rm -f $(DB)
	@logs=$$(mktemp -d "$${TMPDIR:-/tmp}/confit-services.XXXXXX"); \
	 (cd $(API_DIR) && exec $(DOTNET) run > "$$logs/api.log" 2>&1) & api=$$!; \
	 (cd $(SVC_DIR) && exec $(DOTNET) run > "$$logs/svc.log" 2>&1) & svc=$$!; \
	 printf "  Starting services"; \
	 for i in $$(seq 1 $(WAIT_SECS)); do \
	   nc -z localhost $(API_PORT) 2>/dev/null && \
	   nc -z localhost $(SVC_PORT) 2>/dev/null && \
	   { echo " ready"; rm -r "$$logs"; exit 0; }; \
	   kill -0 $$api 2>/dev/null && kill -0 $$svc 2>/dev/null || break; \
	   printf '.'; sleep 1; \
	 done; \
	 echo " failed: both ports were not open within $(WAIT_SECS) s, or a service exited"; \
	 for name in api svc; do echo "--- $$name.log, last 15 lines"; tail -n 15 "$$logs/$$name.log"; done; \
	 for pid in $$api $$svc; do pkill -P $$pid 2>/dev/null; kill $$pid 2>/dev/null; wait $$pid 2>/dev/null; done; \
	 $(MAKE) -s services-stop; \
	 echo "  stopped what was started; the logs are in $$logs"; exit 1

services-stop: ## Kill the processes listening on the User.Api and JustAnotherService ports (not their clients)
	@lsof -ti :$(API_PORT) -sTCP:LISTEN 2>/dev/null | xargs kill -9 2>/dev/null || true
	@lsof -ti :$(SVC_PORT) -sTCP:LISTEN 2>/dev/null | xargs kill -9 2>/dev/null || true

# ── Documentation ───────────────────────────────────────────────────────────────
# Local only: not part of `ci`. The confit-docs skill (.claude/skills/confit-docs) runs this first.
docs.check: ## Check the docs against the code and the example suites (local; not part of ci)
	@python3 $(MAINTAINER_TOOLS)/test_check_docs.py > /dev/null 2>&1 || { echo "the docs checker's tests failed"; python3 $(MAINTAINER_TOOLS)/test_check_docs.py; exit 1; }
	@python3 $(MAINTAINER_TOOLS)/check-docs.py

# Local only: not part of `ci`. The confit-examples skill (.claude/skills/confit-examples) runs this first.
examples.check: ## Report capabilities with no example in the component, integration or AppLauncher suites (local; not part of ci)
	@python3 $(MAINTAINER_TOOLS)/test_example_coverage.py > /dev/null 2>&1 || { echo "the coverage tool's tests failed"; python3 $(MAINTAINER_TOOLS)/test_example_coverage.py; exit 1; }
	@python3 $(MAINTAINER_TOOLS)/example-coverage.py

# Local only: not part of `ci`. Builds the site (npm ci once, then npm run build; needs the network the first time),
# then checks it. The confit-website skill (.claude/skills/confit-website) runs this first; add `ARGS=--live` to also
# compare with the deployed site.
website.check: ## Build the website and check it: routes, search, links, images, page heads (local; ARGS=--live adds the deployed site)
	@python3 $(MAINTAINER_TOOLS)/test_check_website.py > /dev/null 2>&1 || { echo "the website checker's tests failed"; python3 $(MAINTAINER_TOOLS)/test_check_website.py; exit 1; }
	@python3 $(MAINTAINER_TOOLS)/check-website.py $(ARGS)

# Local only. The whole picture: every capability found in src/ and the suites that show it.
capabilities: ## List every capability with the example suites that demonstrate it (local)
	@python3 $(MAINTAINER_TOOLS)/example-coverage.py --matrix

# ── Agent skills ────────────────────────────────────────────────────────────────
# The tools' own tests: proof that check-testcases.py and verify-suite.sh report what they claim to. The PyYAML half runs
# only where PyYAML is installed; the run says which parts ran.
tools.check: ## Test tools/check-testcases.py and tools/verify-suite.sh: each reports what it claims to
	@python3 tools/test_check_testcases.py > /dev/null 2>&1 || { echo "the tools' tests failed"; python3 tools/test_check_testcases.py; exit 1; }
	@echo "  ✓ tools tests passed"

skills: tools.check ## Test the agent-skill tools, then validate them against every example suite
	@log=$$(mktemp "$${TMPDIR:-/tmp}/confit-skills.XXXXXX"); \
	 for p in example/User.ComponentTests example/User.IntegrationTests example/User.ComponentTests.AppLauncher; do \
	   printf "  %-42s" "$$p"; \
	   { python3 tools/check-testcases.py "$$p" && bash tools/verify-suite.sh "$$p"; } > "$$log" 2>&1 \
	     || { echo "FAILED"; cat "$$log"; rm -f "$$log"; exit 1; }; \
	   echo "ok"; \
	 done; \
	 rm -f "$$log"; \
	 echo "  ✓ Skill scripts clean on all example suites"

# ── Package ─────────────────────────────────────────────────────────────────────
pack.check: ## Pack the library and prove a clean consumer gets its test files and no FluentAssertions
	@DOTNET="$(DOTNET)" bash tools/pack-check.sh

# ── Pipelines ───────────────────────────────────────────────────────────────────
ci: build test component.applauncher skills pack.check integration ## Full pipeline: build, unit, component, AppLauncher, tools tests, skills, pack, integration

clean: services-stop ## Stop services, remove build artefacts (src, test, example) and the SQLite DB
	@rm -f $(DB)
	@find src test example -type d \( -name bin -o -name obj \) -not -path '*/node_modules/*' \
	  -exec rm -rf {} + 2>/dev/null || true
	@echo "  ✓ Cleaned"
