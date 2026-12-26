# Contributing

Thanks for your interest. Issues and pull requests are welcome.

## Before you start

- For a bug, open an issue with the package version, OS, .NET version and the steps to reproduce it. For a security problem, follow [SECURITY.md](SECURITY.md) instead.
- For a new feature or a larger change, open an issue first so we can agree on the approach.

## Build and test

You need the .NET 11 SDK (see `global.json`) and the .NET 8 and .NET 10 runtimes for the net8.0 and net10.0 tests.

```bash
dotnet build -c Release
dotnet test --solution CspDotnet.slnx -c Release
dotnet pack -c Release -o artifacts
```

Warnings are errors. CI runs the build and tests on Ubuntu, Windows and macOS, on `net8.0`, `net10.0` and `net11.0`, and packs on Ubuntu.

On Windows, a deeply nested clone can exceed the 260 character path limit. Clone to a short path such as `C:\src\csp-dotnet`, and run `git config core.longpaths true`.

## Pull requests

- One change per pull request, on a branch off `main`.
- Keep changes small and match the style of nearby code (`.editorconfig` is enforced in the build).
- Add tests that fail without your change. Cover all target frameworks, and Windows and Unix paths where files are involved.
- Public API changes go in `src/CraftSharingProtocol/PublicAPI.Unshipped.txt`. The build lists what is missing.
- Add a line to `CHANGELOG.md`.
- Code, comments, commit messages and pull request text are in plain English. Commit messages are short and imperative, for example `Add RFC 8785 canonicalizer`.

## Spec and conformance

- `spec/0.19.0/` is a byte-exact copy of the upstream spec. Do not edit it by hand; run `bash tools/sync-spec.sh`.
- `tests/CraftSharingProtocol.Conformance` runs every official conformance case as its own test. Unsupported operations are skipped with a reason and never count as passed. [CLAUDE.md](CLAUDE.md) explains how to enable an operation.

## License

By contributing, you agree that your contributions are licensed under the Apache License 2.0, as described in [LICENSE](LICENSE).
