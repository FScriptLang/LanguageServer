.PHONY: build test host-build host-test publish verify-distribution test-release-management format-changelog check-changelog-format release-prepare release-check

version ?= 0.0.0
revision ?= $(shell git rev-parse HEAD)
server = src/FScript.LanguageServer/FScript.LanguageServer.csproj
tests = tests/FScript.LanguageServer.Tests/FScript.LanguageServer.Tests.csproj
TB_FLAGS ?= --retry
TB_PARALLEL ?=

build:
	FSCRIPT_BUILD_VERSION=$(version) TB_PARALLEL=$(TB_PARALLEL) .build/run-terrabuild.sh build $(TB_FLAGS)

test: check-changelog-format
	rm -f tests/FScript.LanguageServer.Tests/TestResults/results.trx
	FSCRIPT_BUILD_VERSION=$(version) TB_PARALLEL=$(TB_PARALLEL) .build/run-terrabuild.sh test --restore $(TB_FLAGS)
	node --input-type=module -e "import {verifyTestReports} from './.github/scripts/verify-test-reports.mjs'; verifyTestReports(['tests/FScript.LanguageServer.Tests/TestResults/results.trx']);"

host-build:
	dotnet build LanguageServer.sln -c Release -p:Version=$(version)

host-test: check-changelog-format
	dotnet test LanguageServer.sln -c Release -p:Version=$(version) --logger "trx;LogFileName=results.trx"

publish:
	rm -rf .out/server
	dotnet publish $(server) -c Release --self-contained false -p:UseAppHost=false -p:PublishAot=false -p:Version=$(version) -o .out/server

# Exercise the actual published dependency tree, including configured provider loading.
verify-distribution: publish
	rm -f tests/FScript.LanguageServer.Tests/TestResults/distribution.trx
	FSCRIPT_RELEASE_SERVER_DIR="$(CURDIR)/.out/server" FSCRIPT_RELEASE_VERSION=$(version) dotnet test $(tests) -c Release -p:Version=$(version) --logger "trx;LogFileName=distribution.trx"
	node --input-type=module -e "import {verifyTestReports} from './.github/scripts/verify-test-reports.mjs'; verifyTestReports(['tests/FScript.LanguageServer.Tests/TestResults/distribution.trx']);"
	node .github/scripts/package-language-server.mjs .out/server .out $(version) $(revision)

test-release-management: check-changelog-format
	npm ci --prefix .github/scripts --ignore-scripts --no-audit --no-fund
	node --test .github/scripts/test-*.mjs

format-changelog:
	.github/scripts/format-changelog.sh

check-changelog-format:
	.github/scripts/format-changelog.sh --check

release-prepare:
	.github/scripts/release.sh "$(version)" "$(dryrun)"

release-check:
	node .github/scripts/validate-release.mjs "$(version)"

.PHONY: test-local-engine
test-local-engine:
	bash .build/test-local-engine.sh
