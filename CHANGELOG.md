# Changelog

## [Unreleased]

- Verify the Terrabuild download before using it in CI.
- Run Linux builds in disposable VirtualRunner VMs.
- Verify the packaged language server on Apple silicon before publication.

## [0.3]

### [v0.3.0]

- Use FScript 0.99.0 for .NET and NuGet imports, named arguments and mutually recursive types.
- Verify navigation, hover and field completion for mutually recursive types with a compatible engine.
- Offer explicit interface members in .NET completions and treat `use` as an identifier.
- Track each `(name: value)` and the piped input in .NET completions and signature help.
- Navigate and rename named arguments and optional parameters in the same file with a compatible engine.
- Recognize arithmetic constants and flag enum combinations in match patterns with a compatible engine.
- Complete closed generic .NET and NuGet types and show signatures for constructors and indexers with a compatible engine.
- Show nested collection types inferred for .NET and NuGet calls with a compatible engine.
- Complete .NET and NuGet imports, show projected signatures and documentation, and navigate or rename file-local aliases with a compatible engine.
- Complete extension members after a dot and navigate to their declarations with a compatible language engine.
- Complete imported names through their aliases and hide private bindings, types and fields with a compatible language engine.
- Show single-case union parameters in function signatures and resolve their payload names in the body with a compatible language engine.
- Highlight grouped and hexadecimal integers and range endpoints. Show `Int.mod` in completion, hover and definition lookup when the language engine provides it.

**Full Changelog**: https://github.com/FScriptLang/LanguageServer/compare/v0.2.1...v0.3.0

## [0.2]

### [v0.2.1]

- Use FScript 0.98.1 to infer bounded integer types for generic host results from later uses.

**Full Changelog**: https://github.com/FScriptLang/LanguageServer/compare/v0.2.0...v0.2.1

### [v0.2.0]

- Analyze FScript 0.98.0 bounded integers and annotated values, including range diagnostics, hover text and inferred types.

**Full Changelog**: https://github.com/FScriptLang/LanguageServer/compare/v0.1.2...v0.2.0

## [0.1]

### [v0.1.2]

- Update editor analysis to FScript 0.97.1 and Extensibility 3.0.1 on .NET 11.0.1.

**Full Changelog**: https://github.com/FScriptLang/LanguageServer/compare/v0.1.1...v0.1.2

### [v0.1.1]

- Use FScript 0.97.0 for faster parsing and type inference during editor analysis.
- Link agent development guidance to the organization Playbook.

**Full Changelog**: https://github.com/FScriptLang/LanguageServer/compare/v0.1.0...v0.1.1

### [v0.1.0]

- Include verified server downloads in GitHub build artifacts.
- Preserve server binaries and executed test reports when restoring cached builds.
- Build and test with the shared FScript Terrabuild workspace and latest stable Terrabuild.
- Release the FScript language server independently with its own language dependencies and verified portable downloads.

**Full Changelog**: https://github.com/FScriptLang/LanguageServer/compare/a00b17f3921f222bdb920bcacc08ba191b8becbb...v0.1.0
