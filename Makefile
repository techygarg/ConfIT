# ConfIT — local build and test
# Requires .NET 9 SDK or later (uses ~/.dotnet if available).

DOTNET     := $(shell [ -x "$(HOME)/.dotnet/dotnet" ] && echo "$(HOME)/.dotnet/dotnet" || echo "dotnet")
BUILD_OPTS := --configuration Release --verbosity quiet -nologo -p:WarningLevel=0 -p:NoWarn=NU1510
TEST_OPTS  ?= --logger "console;verbosity=minimal" -nologo -p:WarningLevel=0 -p:NoWarn=NU1510
API_PORT  := 5170
SVC_PORT  := 9999
DB        := example/User.Api/User.db
# The maintainer skills' checkers (docs, example coverage). tools/ holds only what users and CI run.
MAINTAINER_TOOLS := .claude/skills/tools

.PHONY: default help build unit component component.applauncher test integration services-start services-stop skills docs.check examples.check capabilities website.check pack.check ci clean

default: build test

# ── Help ────────────────────────────────────────────────────────────────────────
help: ## Show available targets
	@grep -E '^[a-zA-Z_.-]+:.*## ' $(MAKEFILE_LIST) \
	  | sort \
	  | awk 'BEGIN {FS=":.*## "}; {printf "  \033[36m%-20s\033[0m %s\n", $$1, $$2}'

# ── Build ───────────────────────────────────────────────────────────────────────
build: ## Build library and all example projects
	@echo "Building library..."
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
	@dotnet build example/User.Api --verbosity quiet -nologo
	@$(DOTNET) test example/User.ComponentTests.AppLauncher $(TEST_OPTS)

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
services-start: services-stop ## Wipe DB, start services, block until both ports are ready
	@rm -f $(DB)
	@(cd example/User.Api && $(DOTNET) run > /dev/null 2>&1) & \
	 (cd example/JustAnotherService && $(DOTNET) run > /dev/null 2>&1) & \
	 printf "  Starting services"; \
	 for i in $$(seq 1 30); do \
	   nc -z localhost $(API_PORT) 2>/dev/null && \
	   nc -z localhost $(SVC_PORT) 2>/dev/null && \
	   echo " ready" && exit 0; \
	   printf '.'; sleep 1; \
	 done; echo " timed out"; exit 1

services-stop: ## Kill any running User.Api / JustAnotherService processes
	@lsof -ti :$(API_PORT) 2>/dev/null | xargs kill -9 2>/dev/null || true
	@lsof -ti :$(SVC_PORT) 2>/dev/null | xargs kill -9 2>/dev/null || true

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
skills: ## Validate the agent-skill tooling against every example suite
	@for p in example/User.ComponentTests example/User.IntegrationTests example/User.ComponentTests.AppLauncher; do \
	   printf "  %-42s" "$$p"; \
	   python3 tools/check-testcases.py "$$p" > /tmp/confit-skills.log 2>&1 \
	     || { echo "FAILED"; cat /tmp/confit-skills.log; exit 1; }; \
	   bash tools/verify-suite.sh "$$p" >> /tmp/confit-skills.log 2>&1 \
	     || { echo "FAILED"; cat /tmp/confit-skills.log; exit 1; }; \
	   echo "ok"; \
	 done
	@echo "  ✓ Skill scripts clean on all example suites"

# ── Package ─────────────────────────────────────────────────────────────────────
pack.check: ## Pack the library and prove a clean consumer gets its test files and no FluentAssertions
	@DOTNET="$(DOTNET)" bash tools/pack-check.sh

# ── Pipelines ───────────────────────────────────────────────────────────────────
ci: build test component.applauncher skills pack.check integration ## Full pipeline: build + unit + component + skills + pack + integration

clean: services-stop ## Stop services, remove build artefacts and SQLite DB
	@rm -f $(DB)
	@find . -type d \( -name bin -o -name obj \) -not -path '*/node_modules/*' \
	  -exec rm -rf {} + 2>/dev/null || true
	@echo "  ✓ Cleaned"
