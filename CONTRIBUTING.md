# Contributing

Contributions and reproducible bug reports are welcome. Read [README.md](README.md), [ARCHITECTURE.md](ARCHITECTURE.md) and [BUILD.md](BUILD.md) before making changes. AI-assisted contributions should also follow [AGENTS.md](AGENTS.md); contributors are responsible for understanding and verifying submitted code.

## Issues and proposals

For ordinary bugs include the affected version, environment, minimal reproduction, expected and actual behavior. Discuss substantial features or breaking changes before investing in implementation. Avoid sharing confidential data or production credentials.

## Pull requests

Keep PRs focused and separate unrelated refactoring. Explain why the change is needed, how it fits existing abstractions, and any compatibility impact. Include relevant regression tests and update documentation for changed behavior.

For callback changes, identify the native FUSE API/version, OS/architecture, ownership and result semantics. Include native shim regressions where relevant; separate mounted verification from ABI checks. Explain effects on existing implementations and affected overloads. Test concurrent behavior and failure cleanup where applicable.

Check authoritative specifications where applicable, identify relevant sections and distinguish known behavior from assumptions. State the actual build/test commands, results, platforms and limitations; do not describe unrun tests as passed. Disclose the origin and license of reused code and fixtures. Follow [LICENSE.txt](LICENSE.txt) and retain applicable notices.

Maintainers decide acceptance, merging and release/publishing changes; a passing CI run does not by itself establish correctness.

## Compatibility and package documentation

Describe source, binary and behavioral compatibility separately. For a breaking
change, show the previous signature, the replacement and what an implementation
must do differently. Include a regression check that exercises the change.

Keep the [consumer README](docs/nuget-readme.md), [migration guide](docs/migrating-to-3.0.md),
[coding agent prompt](docs/agent-migration-prompt-3.0.md)
and release notes in [the library project](FuseDotNet/FuseDotNet.csproj) consistent.
Use absolute links to external resources in packaged Markdown and include enough
detail to migrate offline. Keep contributor and publishing instructions in the
repository. Follow the [package checks](BUILD.md#packages) before submitting packaging changes.
