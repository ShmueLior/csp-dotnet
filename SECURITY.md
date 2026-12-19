# Security policy

## Supported versions

Only the latest preview release of `CraftSharingProtocol` and `CraftSharingProtocol.Mcp` gets security fixes.

## Report a vulnerability

Do not open a public issue for a security problem.

Report it privately through GitHub: open the repository's Security tab and choose "Report a vulnerability". Include:

- the affected package and version,
- what an attacker can do and what they need (for example a crafted store, a malicious backend, or a local user),
- steps or a minimal store to reproduce it.

You should get a first reply within 7 days. Fixes are released as a new preview and noted in [CHANGELOG.md](CHANGELOG.md).

## Scope

In scope:

- Reading content from a configured store that was not verified against its manifest and digests.
- Escaping a store root, following links, or reading files outside a configured store.
- Returning `CRAFT.md` guide text through `csp_get_craft` without a matching human approval for that exact revision digest.
- Approving a revision through MCP tools alone, without a human.
- Untrusted store text that is not marked as untrusted, or that can hide content from the reviewer (control or invisible format characters).
- Crashes or unbounded resource use caused by store or backend data.

Out of scope:

- An agent or user that can already run arbitrary commands or write files as your user. Such an agent can edit the approval ledger and the stores directly. See the known limit in [README.md](README.md#approval-and-security-model).
- Stores you add to the config yourself and that you control. The server trusts the store list, not the store content.
- Bugs in MCP hosts.
