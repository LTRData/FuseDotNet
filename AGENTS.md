# FuseDotNet agent instructions

Read [ARCHITECTURE.md](ARCHITECTURE.md), [BUILD.md](BUILD.md) and [CONTRIBUTING.md](CONTRIBUTING.md). This is a low-allocation FUSE 3 wrapper for Linux and FreeBSD, not a general filesystem implementation.

- Check native libfuse headers and applicable POSIX/platform documentation before changing callback signatures, constants, layout, error handling or filesystem semantics. Native ABI varies by OS and architecture; do not assume Linux and FreeBSD values or layouts are interchangeable.
- Preserve callback-owned memory lifetimes, resource ownership, exception translation, thread safety and mount/unmount lifecycle. Do not retain native buffer views beyond callbacks or add unnecessary string/array allocations.
- Preserve the public callback contract unless a breaking change is explicitly approved. In 3.x, `IFuseOperations` owns flagged rename and configurable initialization. Select paired overloads by native pointer presence, even when `Context` is null. Return the appropriate failure for unsupported operations.
- For approved breaks, document source, binary and behavioral effects in the [migration guide](docs/migrating-to-3.0.md). Update the [NuGet README](docs/nuget-readme.md) and library release notes, and [verify the package](BUILD.md#packages).
- Keep sample behavior separate from wrapper guarantees. For open flags, rename, timestamps and other filesystem semantics, use native reference values and regression tests; consult [open flags migration](docs/open-flags-migration.md).
- Preserve supported target frameworks and conditional platform paths. Run native shim tests on the relevant host; report live mount tests separately from shim checks.
- Keep changes scoped. Report commands actually run, untested targets and limitations; do not change release/signing policy or merge PRs without explicit authorization.
