# Language server architecture

`FScript.CSharpInterop` is an F# library containing editor analysis, symbols,
protocol DTOs, configuration/provider integration, and C#-friendly entry points.
It consumes released Language and Runtime packages. `FScript.LanguageServer` is
the C# executable responsible for stdio JSON-RPC framing and dispatch. Neither
project depends on FScript source or on an installed CLI.

Tests exercise both interop APIs and real server subprocesses. Four frozen sample
inputs live in `tests/Fixtures/Samples`. SDK-only Valid/Conflict providers were
copied from the original repository for isolated environment-loading tests;
they are test fixtures, not production dependencies. See [source origin](../../MIGRATION.md).

Server, extension, and language have independent release streams. Server
assemblies carry the LSP release version; Language/Runtime retain the versions
of their NuGet packages, and Extensibility retains its own SDK identity.
Packaging derives the engine version from the published `.deps.json` and
rejects mismatched Language/Runtime versions. The staged-server suite verifies
the actual assembly identities and real provider loading before archiving.

Terrabuild builds and tests the project graph in the public .NET SDK container,
using the same workspace ID as FScript and the latest stable selector. Project
inputs include central build/package configuration and regression fixtures;
server source is a real dependency of the test project. Cached test reports are
explicitly restored. Host SDK checks remain available, and release staging is
validated outside the build cache. CI builds and tests the solution, publishes a portable framework-dependent
distribution, tests it again, then packages all dependencies and nested resources.
The tag workflow validates canonical tags, matching release branches, and tagged
changelog notes before calling the same credential-free CI. Only after it passes
does the restricted publication job publish the exact verified artifact. Retries
never overwrite published assets. Managed server releases do not require native
macOS signing or the FScript CLI's release credentials.

Clients acquire stable LSP releases from FScriptLang/LanguageServer with a minimum
version and no upper bound. Schema 2 metadata distinguishes the source repository,
server version, engine version, runtime, and commit. Caches must be separated by
repository so historical FScript-owned servers cannot shadow independent releases.
The required .NET runtime comes from the selected manifest, allowing a newer LSP
to change runtime without requiring a client release solely for that setting.

See the [distribution specification](../specs/language-server-distribution.md)
and [LSP features](../specs/lsp-inlay-hints.md). Language/runtime and environment
semantics remain specified in [FScript](https://github.com/FScriptLang/FScript/tree/main/docs/specs).

## CLR imports

`LspRuntimeExterns` retains one trusted environment and an editor catalog per
server initialization. `LspClr` bridges the source snapshots and the runtime's
member descriptions to the [editor features](../specs/clr-imports.md).
`LspSymbols` indexes receiver types and alias ranges with each document.
`LspHandlers` refreshes dependents and serves requests. Package and assembly
resolution stay in Runtime. The temporary compatibility adapter keeps normal
builds on the 0.98.1 engine until the direct import APIs are released.
