# CLAUDE.md

Guidance for work in this repository. Keep changes small, follow existing patterns, and match the style of nearby code.

csp-dotnet is a .NET SDK and a read-only MCP server for the Craft Sharing Protocol (CSP), spec 0.19.0. Library: `src/CraftSharingProtocol` (package `CraftSharingProtocol`, root namespace `CraftSharingProtocol`). Tool: `src/CraftSharingProtocol.Mcp` (command `craft-sharing-mcp`). Tests: `tests/CraftSharingProtocol.Tests`, `tests/CraftSharingProtocol.Conformance`, `tests/CraftSharingProtocol.Mcp.Tests`. Do not use a bare "Csp" in public type or package names (it reads as Content Security Policy).

## Working rules

- Work is split into units (C1, C2, ...) on the project board. One unit = one branch = one PR.
- Before coding, write a short plan in the unit's card.
- Never merge, create tags or releases, publish to NuGet, change repo visibility, or post anywhere public. Push only your own feature branch.
- CI must be green on ubuntu-latest, windows-latest and macos-latest, on net8.0, net10.0 and net11.0, before review.
- Code, comments, commits and PR text are in English, plain and short. Do not use em dashes.
- Commit messages are short and imperative, for example `Add RFC 8785 canonicalizer`.

## Build and test

You need the .NET 11 SDK (see `global.json`) and the .NET 8 and .NET 10 runtimes for the net8.0 and net10.0 tests.

```bash
dotnet build -c Release
dotnet test --solution CspDotnet.slnx -c Release
dotnet test --project tests/CraftSharingProtocol.Conformance/CraftSharingProtocol.Conformance.csproj -c Release -f net10.0
```

Warnings are errors (`TreatWarningsAsErrors`, `AnalysisLevel` latest-recommended, `EnforceCodeStyleInBuild`). Public members in packable projects need XML docs; test projects suppress CS1591.

On Windows, a deeply nested clone can exceed the 260-character path limit during build. Clone to a short path such as `C:\src\csp-dotnet`, and set `git config core.longpaths true`.

## Code

- File-scoped namespaces, private fields `_camelCase`, usings outside the namespace. See `.editorconfig`.
- The library is AOT-compatible (`IsAotCompatible`): no reflection-based JSON, use source-generated serializer contexts. YamlDotNet is its only runtime dependency. Do not add JsonSchema.Net or other runtime packages.
- Package versions live in `Directory.Packages.props`. All planned versions are already there; a project adds a `PackageReference` without a version.
- New or changed public API must be added to `src/CraftSharingProtocol/PublicAPI.Unshipped.txt`. The build lists what is missing. Leave `PublicAPI.Shipped.txt` alone.
- `CspSpecification.Version` is the single source of the implemented spec version.
- Library namespaces have folders already: `Spec`, `Identifiers`, `Json`, `Yaml`, `Model`, `Integrity`, `Lifecycle`, `State`, `FileStore`. Delete a folder's `.gitkeep` when you add its first file.

## Spec

- `spec/0.19.0/` is a byte-exact copy of upstream at the commit in `spec/0.19.0/SPEC_COMMIT`. Never edit it by hand; run `bash tools/sync-spec.sh`. CI runs `bash tools/sync-spec.sh --check`.
- Never parse and re-serialize fixture bytes before validation. Git keeps them unconverted (`spec/** -text`).
- See `spec/README.md` for the layout and how to port to a new spec version.

## Conformance

`tests/CraftSharingProtocol.Conformance` runs every case in `spec/0.19.0/conformance/cases/` as its own test, named `suite:id`. Only the boolean `valid` is compared. Unsupported cases are skipped with a reason and never count as passed.

To enable an operation:

1. Add one file `Operations/<Name>Handler.cs` with a class implementing `IOperationHandler` (public parameterless constructor). It is discovered automatically; do not edit a shared dispatcher.
2. In `Run`, read inputs from `testCase.Input` and byte inputs with `context.ReadBytes(...)`, call the SDK, and return `CaseOutcome.Executed(verdict)`.
3. If only part of an operation works yet, return `CaseOutcome.Unsupported("operation:detail", reason)` for the rest, for example `parse_object:yaml`.
4. Update `unsupported-operations.txt` (one sorted key per line): remove the operation, add any `operation:detail` keys still skipped. `SummaryTests` fails if the list and the run differ.

The write operations (`publish_pinned_asset`, `retry_update`, `fetch_unpinned_asset`, `deprecate_with_stale_digest`) stay unsupported for good: this is a read-only client.

## Parallel sessions

Several units may run at the same time (after C1: C2, C4 and C7; after C3: C5 and C6). To avoid conflicts:

- Use a separate git worktree and a separate branch off `main` per unit.
- Touch only your own project folder or library namespace.
- Do not edit `.csproj` files, `Directory.*.props`, `Directory.*.targets`, `Directory.Packages.props` or `CspDotnet.slnx`. C1 created all MVP projects and package versions. If a change there is truly needed, say so in the PR.
- Keep edits to shared files minimal and append-only: `tests/CraftSharingProtocol.Conformance/unsupported-operations.txt` and `src/CraftSharingProtocol/PublicAPI.Unshipped.txt`.
- Rebase on `main` before review.

## Self-check before review

- `dotnet test --solution CspDotnet.slnx -c Release` is green on net8.0, net10.0 and net11.0 with 0 warnings.
- `unsupported-operations.txt` and `PublicAPI.Unshipped.txt` are updated if needed.
- `CHANGELOG.md` has a bullet under Unreleased.
- New tests fail without the change and cover edge cases (all target frameworks, Windows and Unix paths where files are involved).
- The PR states which conformance cases now run and the per-operation counts.
