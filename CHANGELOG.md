# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Package versions follow the CSP spec version.

## Unreleased

### Added

- Solution scaffold: `CraftSharingProtocol` SDK and `CraftSharingProtocol.Mcp` tool projects (placeholders), three test projects, central package management and CI on Ubuntu, Windows and macOS.
- Vendored CSP 0.19.0 spec (schemas, OpenRPC, conformance corpus) with `tools/sync-spec.sh` and a weekly upstream watch.
- Strict JSON reader (`StrictJson`) and RFC 8785 canonical JSON (`CanonicalJson`) with SHA-256 digests; the JSON `parse_object`, `canonical_json` and `index_digest` conformance cases now run.
- `CRAFT.md` frontmatter: `Frontmatter.Split`, a strict YAML 1.2.2 Core schema parser (`Frontmatter.ParseMapping`) and the canonical writer (`CanonicalCraftDocument`); the YAML `parse_object` and `canonical_craft_document` conformance cases now run.
- Conformance runner that loads all 475 official cases and reports unsupported operations as skipped.
- Internal safe file access layer (`FileStore`) for local `csp+file` stores: no-follow, handle-relative opens on Linux, macOS and Windows, with type, link count, size and root containment checked on the opened file (data-model 7.1.1).
- Typed identifiers (`StoreUri` with `csp+file` normalization, `CraftUri`, `CraftId`, `RevisionDigest`, `Timestamp`) and validated resource models (`CraftManifest`, `CraftIndex`, `StoreMetadata`, `CraftTombstone`, a fail-closed `CraftMetadata` subset) with rule and JSON Pointer errors and a `csp_spec` 0.19.x gate. `CanonicalJson.Sha256Digest` now returns a `RevisionDigest`. 82 `schema` conformance cases now run.
- Lifecycle policy (`LifecyclePolicy`, `LifecycleLabels`) and consumer state (`IConsumerStateStore`, in-memory and JSON file stores) that reject index rollback, cleared deletions and tombstone changes; the 9 `index_history` conformance cases now run.
- Revision verification (`Integrity`): `RevisionVerifier` runs the data-model 7.2 checks in order for complete and partial file sets, verifies `crafts/fetch` projections and assets, and `ManifestDiff` reports every changed file declaration. Manifest paths are checked for NFC, byte limits and Unicode Default Case Folding collisions (generated table, `tools/generate-case-folding.sh`). The `revision`, `content` and `manifest_diff` conformance cases now run, except four `evidence` cases that need full metadata support. `Frontmatter.Split` now requires a line ending after the closing delimiter.
- `UserUri` identifier and `DiscoveryLimits` model, more `csp+https` StoreUri normalization tests; the `common` schema conformance cases now run.
- Full Craft metadata validation (data-model 3.2 and 4): typed `preferences`, `effort`, `evidence`, `funding`, `related_crafts` and `extensions` replace the fail-closed list, `CraftMetadata.ParsePublished` applies the publication boundaries, and `CraftMetadata.CheckAncestry` checks identity, parent digest and provenance preservation. The `metadata` (12), `metadata_history` (10) and the `craft_metadata`, `craft_metadata_published`, `evidence` and `audience` schema conformance cases now run.
- `craft-sharing-mcp` tool: `serve` (stdio MCP server), `doctor`, a validated config file, and the read-only tools `csp_list_stores` and `csp_search_crafts` with quoted untrusted text, coverage reporting and structured output. Runs against a store backend interface; the native reader is wired in a later unit.
- JSON-RPC 2.0 over stdio (`CraftSharingProtocol.Transport`): `StdioTransport` starts a backend without a shell, reads newline frames with a hard byte limit (limit + 1 detection, oversized or unterminated frames close the connection) and drains stderr into a bounded tail; `JsonRpcConnection` matches out-of-order responses, rejects unknown or duplicate IDs and supports local cancellation; every standard JSON-RPC and protocol-errors.md code maps to a typed `JsonRpcErrorException`.
- Native file-store reader (`FileCraftStore`, `ICraftStoreBackend`) for local `csp+file` stores in the `.csp_store/` layout: resolve, list, fetch and metadata search (keywords and phrase, Unicode case folding, filters, the five ranking keys, match evidence and coverage). Every read goes through the safe file access layer, revisions are verified before use, and lifecycle and consumer state apply on fetch.
- Vendored the CSP 0.19.0 spec prose (`spec/`, `docs/MINIMAL.md`, `docs/build-a-backend.md`) so units can read it from the repo.
