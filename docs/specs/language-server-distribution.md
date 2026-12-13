# Language-server distribution

## Ownership and independent versions

Canonical stable `vX.Y.Z` releases in **FScriptLang/LanguageServer** publish
`fscript-lsp-X.Y.Z-dotnet.zip` and `fscript-lsp-X.Y.Z.json`. The server version
is independent of the FScript language version and VS Code extension version.
A server-only correction requires only a server release.

Language and Runtime are consumed through exact, matching released NuGet
versions selected by `FScriptVersion` in Directory.Build.props. This selects the
language API required by that server source and the engine distributed with that
release. The installed CLI does not supply the server's libraries. No upper bound
on the separately installed CLI is introduced by this contract. LSP acquisition
never installs or updates the CLI.

## Release assets

The ZIP is a portable framework-dependent .NET distribution with no native
apphost. It contains server, CSharpInterop, Language, Runtime, Extensibility,
all published managed dependencies and resource subdirectories, dependency and
runtime configuration files, and `server.json` at its root. The runtime configuration requests the latest patch supplied by the build SDK. The manifest records the major and minor version for runtime acquisition.

Server and CSharpInterop assembly versions match the LSP release. Language and
Runtime retain the selected NuGet version, and Extensibility retains its SDK
identity. The staged server must pass the full regression suite, including real
provider loading and identity checks, before packaging and publication.

Schema 2 external manifests have this shape (versions are illustrative):

```json
{
  "schemaVersion": 2,
  "repository": "FScriptLang/LanguageServer",
  "version": "1.0.0",
  "fscriptVersion": "0.96.1",
  "revision": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "runtime": "11.0",
  "archive": {
    "name": "fscript-lsp-1.0.0-dotnet.zip",
    "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
  }
}
```

`revision` is the full server source commit. `fscriptVersion` is derived from
its published dependency graph; packaging rejects mismatched Language/Runtime
versions. `runtime` is the required .NET major/minor. `sha256` covers the exact
ZIP bytes. Embedded `server.json` contains the same metadata except `archive`.
The client verifies all embedded provenance against the external manifest.
Incompatible schemas require a new schema number.

Schema 1 historical assets remain on FScript releases for older extensions.
They are neither migrated nor relabeled. Independent releases use a separate
repository-scoped cache; old numeric server versions cannot shadow this stream.

## Client selection and updates

The extension declares `repository: "FScriptLang/LanguageServer"`, a canonical
numeric `minimumVersion`, and a default `runtime` for custom local server paths.
There is no maximum server version. It selects stable canonical releases with
both assets, excluding drafts and prereleases, in semantic version order.
Future server releases must preserve client compatibility; a protocol change
requiring client work is coordinated with an extension release.

A healthy cached server meeting the minimum starts immediately. First use
downloads the newest stable server meeting the minimum. An exact user version
pin must meet that minimum and selects that release even when newer cached
versions exist. Custom server paths bypass managed acquisition and updates.

Update checks offer newer releases without silently replacing the running
server. Pins suppress upgrade offers. Background failures log and preserve the
running server; explicit checks report errors. Accepted updates take effect
after reload. Previous healthy versions remain available for offline rollback.

## Verification, runtime, and execution

The client verifies repository, schema, server and engine versions, runtime,
source revision, archive name, and SHA-256. Extraction accepts only portable
relative ordinary files/directories, rejecting traversal, symlinks, duplicate
paths, and oversized downloads or expanded contents. The staged server is
validated before atomic installation. Failed or concurrent installs cannot
expose partial distributions or destroy other cached versions.

The .NET runtime comes from the selected release's verified metadata, allowing
runtime changes without an extension release solely for a runtime setting.
The client launches the server DLL over stdio on the extension host, including
remote hosts. Workspace trust still controls provider registration and execution.

The tag workflow validates release branch membership and nonempty tagged notes
with their compare link, then runs the same credential-free build and server
tests as PRs. Only its publication job receives GitHub write access, inside the
release environment. Retries retain already-published verified assets; pushed
tags and release bytes are immutable.
