# Vendored CSP specification

`spec/0.19.0/` is an unmodified copy of files from the Craft Sharing Protocol specification:

- Source: https://github.com/craftsharingprotocol/craftsharingprotocol
- Tag: `csp--v0.19.0`
- Commit: `d21da26e3308d57c64d7720226736c77cda536e7` (recorded in `0.19.0/SPEC_COMMIT`)
- License: Apache-2.0, Copyright 2026 ServiceNow. The upstream license is kept at `0.19.0/LICENSE`.

Do not edit these files by hand. `tools/sync-spec.sh` writes them from the pinned commit, and `tools/sync-spec.sh --check` (run in CI) fails if they differ from upstream by a single byte. Git never converts their line endings (`spec/** -text` in `.gitattributes`), because fixture bytes feed expected SHA-256 digests.

## Layout

| This repo | Upstream path |
| --- | --- |
| `0.19.0/VERSION` | `specification/VERSION` |
| `0.19.0/LICENSE` | `LICENSE` |
| `0.19.0/openrpc.json` | `specification/spec/openrpc.json` |
| `0.19.0/schemas/` | `specification/spec/schemas/` |
| `0.19.0/spec/` | `specification/spec/` prose: `data-model.md`, `protocol.md`, `client-requirements.md`, `protocol-errors.md`, `glossary.md` |
| `0.19.0/docs/` | `specification/docs/MINIMAL.md`, `specification/docs/build-a-backend.md` |
| `0.19.0/conformance/README.md` | `specification/conformance/README.md` |
| `0.19.0/conformance/suite.schema.json` | `specification/conformance/suite.schema.json` |
| `0.19.0/conformance/cases/` | `specification/conformance/cases/` |
| `0.19.0/conformance/fixtures/` | `specification/conformance/fixtures/` (including its `.gitattributes`) |

The conformance README says schema references resolve against `../spec/schemas/`. Here that is `0.19.0/schemas/`; the test harness exposes it as `CaseContext.SchemasDirectory`.

## Porting to a new spec version

The weekly `upstream-watch` workflow (`tools/check-upstream.sh`) fails when upstream `specification/VERSION` or the conformance tree moves past the pinned commit. To port, add `spec/<new>/SPEC_COMMIT`, update the version in `tools/sync-spec.sh`, `Directory.Build.props` and `CspSpecification.Version`, run the sync script, and review the conformance delta.
