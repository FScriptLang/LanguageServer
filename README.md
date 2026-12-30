# FScript Language Server

The independently versioned language server for FScript, used by
[MagnusOpera.fscript for VS Code](https://github.com/FScriptLang/vscode-extension)
and other LSP clients. Language, Runtime, CLI, and the debugger remain in
[FScriptLang/FScript](https://github.com/FScriptLang/FScript).

This repository owns the C# stdio host, the F# analysis/interop implementation,
server regression tests, and portable GitHub Release assets. It consumes released
`MagnusOpera.FScript.Language` and `MagnusOpera.FScript.Runtime` NuGet packages;
no sibling repository, submodule, or source checkout is required.

## Testing direct imports

The server supports [CLR import features](docs/specs/clr-imports.md) with
the released FScript 0.99.0 engine. To test a development engine, run
`make test-local-engine` with the matching FScript branch at `../FScript`
or set `FSCRIPT_SOURCE` to its path. This builds local NuGet packages, stages
a server in `.out/local-engine/server` and runs the protocol tests against it.
The normal build keeps the released engine pin. The local server is for
development only.

## Build and test

Install the latest stable Terrabuild, Docker, the .NET SDK selected by
`global.json`, and Node.js selected by `.nvmrc`. Builds and tests use Terrabuild
workspace `6ae115ba87040d459b6ccf40`, shared with FScript. Keep the selector at
`latest`. The public SDK container is selected in WORKSPACE; no FScript source
or custom container registry credentials are needed.

```sh
make build
make test
make test-release-management
make verify-distribution
```

`make build` and `make test` use the Terrabuild dependency graph and restore
cached test reports. Without shared-cache credentials, use `TB_FLAGS=--local-only`.
CI installs the latest stable Terrabuild and uses local caching without stored
secrets. For explicit host SDK checks, use `make host-build host-test`.

`verify-distribution` publishes a framework-dependent server, runs the regression
suite against that exact staged directory (including SDK provider loading and
assembly identities), and creates a ZIP plus SHA-256/provenance manifest in
`.out/`. Run from a committed checkout so the manifest has a source revision;
the `revision` Make variable can supply a revision for local migration checks.
Run the server with `dotnet .out/server/FScript.LanguageServer.dll`; it uses stdio.

The server requires .NET 11 initially. The client acquires the runtime declared
by each server release. The server distribution includes all managed libraries
and satellite resources, without a native apphost.

## Three independent versions

- The VS Code extension declares a minimum LSP version, without an upper bound.
- Each LSP release has its own `vX.Y.Z` tag and packages a tested FScript engine.
- FScript's Language/Runtime packages and CLI keep the language release version.

`Directory.Build.props` selects the FScript package version, currently `0.99.0`,
and Extensibility SDK version. Exact NuGet references keep Language and Runtime
aligned and prevent a restore from silently selecting another engine. Updating
these dependencies produces an LSP release, usually without an extension release.
The server manifest reports both server and engine versions. The server never
loads Language/Runtime from an independently installed CLI.

CLI installation and selection remain separate for running, testing, REPL, and
debugging. Installing or updating the LSP does not install or replace the CLI.

## Releases

Builds and pull requests run credential-free CI. Canonical server tags run
validation, the complete CI build, tests against the published server, packaging,
and GitHub Release publication. No NuGet, npm, or marketplace package is published
by this repository. No signing credentials are needed for the managed DLL ZIP.

1. Commit the intended changes and concise notes under `## [Unreleased]`.
2. Choose an independent server version. For example, to preview `v1.0.0`:
   `make release-prepare version=v1.0.0 dryrun=true`.
3. From a clean `main` or matching maintenance branch, run
   `make release-prepare version=v1.0.0`. This commits only the changelog and
   creates an annotated tag. For a new line, create `release/v1.0` at that commit.
4. Run `make release-check version=v1.0.0`, `make build version=1.0.0`,
   `make test version=1.0.0`, `make test-release-management`, and
   `make verify-distribution version=1.0.0` on the exact release commit.
5. Push the release branch and tag atomically:
   `git push --atomic origin release/v1.0 --follow-tags`. Push the preparation
   commit to `main` too when starting a new line.
6. Watch **Publish language server**, then verify the manifest and archive on
   the GitHub release. Release notes must match the tagged changelog, including
   its compare link.

Before publication, VirtualRunner checks the ZIP checksum and tagged revision,
then initializes and shuts down the packaged server in a disposable arm64 Mac.
The portable server uses the installed .NET host and has no Apple signing key.

Pushed tags and public assets are immutable. Re-run the tag workflow or use
`gh workflow run release.yml --ref vX.Y.Z -f release_tag=vX.Y.Z` at the
current release branch tip. Both tag names must match. An already-published release is checked and
its original bytes retained; different provenance, damaged assets, or changed
notes fail rather than overwrite it. Source corrections require a new patch
version. No tag or initial version was created by the repository migration.

Repository administrators should configure the `release` environment for `v*` release
tags and restrict publication to release owners. The publication job uses only
its job-scoped GitHub token with `contents: write`; build jobs have read access.
Select the **Build and test language server / build** check in branch protection.

See [architecture](docs/architecture/README.md),
[distribution contract](docs/specs/language-server-distribution.md), and
[source provenance](MIGRATION.md).
