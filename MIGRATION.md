# Source origin

The initial server implementation and regression suite were imported from
[FScriptLang/FScript at v0.96.1](https://github.com/FScriptLang/FScript/tree/2a83d89),
commit `2a83d89` (see that repository for history before the split).
The MIT license and original copyright are preserved in LICENSE.

`src/FScript.CSharpInterop` and `src/FScript.LanguageServer` moved here with
`tests/FScript.LanguageServer.Tests`. The SDK-only provider fixtures and four
sample inputs were copied for independent regression tests. FScript retains its
own provider fixtures and samples for CLI/runtime coverage; this repository owns
its test snapshots. Language and Runtime implementations remain in FScript and
are consumed exclusively through released NuGet packages.
