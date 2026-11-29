# Contributor instructions

At task start, read the [FScriptLang Playbook](https://github.com/FScriptLang/Playbook/blob/main/AGENTS.md)
for organization ownership, dependencies, change impact, and release prerequisites.
Use the sibling `../Playbook/AGENTS.md` checkout when available, or the linked
GitHub source otherwise. This file remains the authority for this repository's
implementation and validation procedures.

- This repository owns FScript.CSharpInterop, FScript.LanguageServer, their
  regression tests, LSP specifications, and server GitHub Release assets.
- Language/Runtime implementations, CLI, and debug adapter belong to
  FScriptLang/FScript. Client code, TextMate grammar, VSIX, and marketplaces
  belong to FScriptLang/vscode-extension. Do not duplicate implementations.
- Consume released Language and Runtime NuGet packages at the same exact
  FScriptVersion in Directory.Build.props. Never relabel their assemblies with
  the independently versioned LSP release. Preserve the SDK assembly identity.
- Use the latest stable Terrabuild with WORKSPACE selector latest and shared
  workspace ID 6ae115ba87040d459b6ccf40. make build/test use Terrabuild;
  make host-build/host-test are explicit uncached host SDK checks.
- Run make build, make test, make test-release-management, and
  make verify-distribution before submitting changes. Builds must have zero
  warnings. Cover fixes with regression tests and update relevant specs/docs.
- Keep a top ## [Unreleased] in CHANGELOG.md with short adjacent one-line bullets
  for each change. Run make format-changelog and make check-changelog-format.
- Use canonical vX.Y.Z tags, annotated tags from make release-prepare, and
  matching release/vX.Y branches. make release-check must pass before pushing.
- Never tag or publish a release unless requested. Pushed tags are immutable;
  fixes require a new patch version. Retries must retain existing public assets.
- PR and branch CI must be credential-free with read permissions. Only the
  GitHub publication job may use contents: write, in the release environment.
- Keep schema-versioned provenance, engine version, runtime, and SHA-256 in
  release manifests. Test against the actual published server before packaging.
- Before coordinated pushes, fetch and check intended commits in FScript,
  LanguageServer, and vscode-extension, including work in other chats. Open a
  pull request only when asked. Do not commit generated binaries or test output.
