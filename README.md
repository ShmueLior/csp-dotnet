# csp-dotnet

A .NET SDK and a read-only MCP server for the [Craft Sharing Protocol](https://github.com/craftsharingprotocol/craftsharingprotocol) (CSP), spec 0.19.0.

A craft is a reusable guide for AI agents (a `CRAFT.md` file plus optional assets) kept in a CSP store. This repository gives you:

| Package | What it is |
| --- | --- |
| `CraftSharingProtocol` | SDK library: read, verify and search crafts from CSP stores. |
| `CraftSharingProtocol.Mcp` | `craft-sharing-mcp`, a read-only MCP server and CLI, shipped as a .NET tool. |

Status: preview (`0.19.0-preview.2`). Package versions follow the spec version: `0.19.0-preview.N` for the preview, `0.19.N` from v1.

![craft-sharing-mcp demo](docs/demo.gif)

## Install

You need the .NET 8 or later runtime.

```bash
dotnet tool install -g CraftSharingProtocol.Mcp --prerelease
craft-sharing-mcp --help
```

To update later, run `dotnet tool update -g CraftSharingProtocol.Mcp --prerelease`.

## Quickstart

1. Create a config file. The default location is `config.json` under a `csp-dotnet` folder in your local application data folder:

   | OS | Default path |
   | --- | --- |
   | Windows | `%LOCALAPPDATA%\csp-dotnet\config.json` |
   | macOS | `~/Library/Application Support/csp-dotnet/config.json` |
   | Linux | `~/.local/share/csp-dotnet/config.json` |

   You can also pass `--config <path>` or set `CRAFT_SHARING_MCP_CONFIG`.

   ```json
   {
     "stores": ["csp+file:///srv/crafts"]
   }
   ```

   `stores` lists the local store folders (each one contains a `.csp_store/` directory) as `csp+file` StoreUris. The server reads only these stores. The optional `statePath` is an absolute path to a JSON file that records the newest index each store has shown, so a store cannot roll back to an older one.

   On Windows, write the drive colon as `%3A`: `csp+file:///C%3A/Users/me/crafts`. This is the canonical spelling that the store's own `csp_store.json` must use. `doctor` shows the right spelling if it finds a plain `C:`.

2. Check the setup:

   ```bash
   craft-sharing-mcp doctor
   ```

   `doctor` reads the config, resolves every store and prints `OK`, `WARN` or `ERROR` per line. It exits with a non-zero code if anything failed.

3. Add the server to your MCP host (see [Host setup](#host-setup)). The host starts it as:

   ```bash
   craft-sharing-mcp serve
   ```

   `serve` speaks MCP over stdio. Logs go to stderr.

The server has three tools:

| Tool | What it does |
| --- | --- |
| `csp_list_stores` | Lists the configured stores with their canonical URI and name. |
| `csp_search_crafts` | Searches or browses craft metadata. Each hit has a pinned craft URI with the full revision digest. |
| `csp_get_craft` | Returns a craft's verified metadata and `CRAFT.md` text, only after a human approved that exact revision. |

## Host setup

All snippets assume `craft-sharing-mcp` is on your `PATH` (the .NET global tools folder). If a host cannot find it, use the full path, for example `%USERPROFILE%\.dotnet\tools\craft-sharing-mcp.exe` on Windows or `~/.dotnet/tools/craft-sharing-mcp` on macOS and Linux. To use a config file outside the default location, add `"--config", "<path>"` to `args`.

### Claude Code

macOS, Linux, or a shell that passes `--` through:

```bash
claude mcp add craft-sharing -- craft-sharing-mcp serve
```

Windows PowerShell 5.1 drops the `--` separator, so use `add-json` instead. PowerShell 5.1 also strips plain double quotes inside native arguments, so escape them:

```powershell
claude mcp add-json craft-sharing '{\"type\":\"stdio\",\"command\":\"craft-sharing-mcp\",\"args\":[\"serve\"]}'
```

In PowerShell 7.3 or later, use plain quotes: `'{"type":"stdio","command":"craft-sharing-mcp","args":["serve"]}'`.

Claude Code shows the approval form in the terminal.

### VS Code

Add `.vscode/mcp.json` to the workspace. VS Code uses a top-level `servers` key, not `mcpServers`:

```json
{
  "servers": {
    "craft-sharing": {
      "type": "stdio",
      "command": "craft-sharing-mcp",
      "args": ["serve"]
    }
  }
}
```

The workspace must be trusted. In Restricted Mode (Workspace Trust off) VS Code does not start MCP servers. Use the tools from Copilot Chat in agent mode.

### Cursor

Add the server to `~/.cursor/mcp.json` (all projects) or `.cursor/mcp.json` (one project):

```json
{
  "mcpServers": {
    "craft-sharing": {
      "command": "craft-sharing-mcp",
      "args": ["serve"]
    }
  }
}
```

Use Cursor in local IDE mode. Cloud agents do not run local stdio servers. Cursor shows the approval form, but it joins the lines of the form text into one wrapped paragraph, so the `CRAFT.md` you review there has no line breaks. If you want to read it with its layout, decline and run `craft-sharing-mcp review <pinned craft URI>` in a terminal instead.

### Claude Desktop

Open the config file. On Windows: Settings > Desktop app > Extensions > Manage > Local MCP servers > Edit config. The file is `claude_desktop_config.json`. Its location depends on the install type, so open it from Settings rather than guessing the path.

```json
{
  "mcpServers": {
    "craft-sharing": {
      "command": "craft-sharing-mcp",
      "args": ["serve"]
    }
  }
}
```

After you save, fully quit Claude Desktop (on Windows, right-click the tray icon and choose Quit; closing the window is not enough) and start it again.

Claude Desktop does not support MCP form elicitation. `csp_get_craft` returns `approval_required` with a command like:

```bash
craft-sharing-mcp review "csp+file:///srv/crafts#craft_...@sha256:..."
```

Run it in your own terminal. It prints the full `CRAFT.md`, asks `y/N`, and records the approval. Then ask the agent to call `csp_get_craft` again. No restart is needed.

### Verified hosts

Manual test on Windows 11 with the preview build, December 2026:

| Host | Version | Tools and search | Approval form | Decline | Approve, bound to digest | Revoked and deleted crafts refused |
| --- | --- | --- | --- | --- | --- | --- |
| Claude Code | 2.1.143 | pass | yes, unchecked by default | pass | pass | pass |
| VS Code (Copilot Chat, agent mode) | not recorded | pass | yes, No preselected | pass | pass | pass |
| Cursor (local IDE mode) | 3.35.11 | pass | yes, unchecked by default, newlines flattened | pass | pass | pass |
| Claude Desktop | 2026 (MSIX) | pass | no, CLI `review` fallback | pass (`approval_required`) | pass (CLI) | pass |

## Approval and security model

- **Read-only.** The server never writes to a store. It reads only the stores in the config file.
- **Verified content.** Every revision is checked against its manifest and digests before use. Index rollback, cleared deletions and changed tombstones are rejected.
- **Safe file access.** Store files are opened without following links, relative to the store root, and checked for type, link count, size and root containment on the opened handle.
- **Untrusted text is marked.** Store names, descriptions and match previews are returned as quoted untrusted data.
- **Human approval before guide text.** `csp_get_craft` returns the `CRAFT.md` text only after a human reviewed the full document for that exact revision digest. A new revision needs a new approval. Approval happens through MCP form elicitation (the form is unchecked by default) or through `craft-sharing-mcp review`, which needs an interactive terminal and refuses redirected stdin. Documents over 16 KiB always go to the CLI.
- **No approve tool.** The agent cannot approve anything through MCP. If the user declines, `csp_get_craft` returns `not_approved`, and the agent can call it again to show the form again.
- **Refused crafts.** Revoked and deleted crafts are refused before any approval is offered.
- **Approval ledger.** Approvals are appended to `approvals.jsonl` in the same `csp-dotnet` folder as the default config.

Known limit: the approval gate protects against an agent that only has the MCP tools. An agent that can run arbitrary shell commands as your user can write any file you can write, including the approval ledger and your stores. If you rely on the gate, do not give the same agent unrestricted shell access.

See [SECURITY.md](SECURITY.md) to report a vulnerability.

## SDK

```bash
dotnet add package CraftSharingProtocol --prerelease
```

```csharp
using CraftSharingProtocol.FileStore;

// A store folder that contains a .csp_store/ directory.
var store = new FileCraftStore(["/srv/crafts"]);

var result = store.Search(new CraftSearchRequest { Query = new CraftSearchQuery("retry") });
foreach (var hit in result.Hits)
{
    Console.WriteLine($"{hit.Craft.Metadata.Name}: {hit.Craft.PinnedUri}");
}

// Fetch verifies the revision and applies the lifecycle policy before it returns.
var craft = store.Fetch(result.Hits[0].Craft.PinnedUri);
Console.WriteLine(craft.Revision.Body);
```

The SDK also has typed identifiers (`StoreUri`, `CraftUri`, `RevisionDigest`), resource models with rule and JSON Pointer errors, RFC 8785 canonical JSON, revision verification, and `StdioCraftStore`, a client for CSP backends that speak JSON-RPC over stdio. The library targets `net8.0`, `net10.0` and `net11.0`, is AOT compatible, and depends only on YamlDotNet.

## Build and test

You need the .NET 11 SDK (see `global.json`) and the .NET 8 and .NET 10 runtimes for the net8.0 and net10.0 tests.

```bash
dotnet build -c Release
dotnet test --solution CspDotnet.slnx -c Release
dotnet pack -c Release -o artifacts
```

`tests/CraftSharingProtocol.Conformance` runs the official CSP conformance corpus, vendored under `spec/0.19.0/`. Each case is one test. Operations the SDK does not support are reported as skipped, never as passed.

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to contribute and [CHANGELOG.md](CHANGELOG.md) for changes.

## License

Apache-2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE). The vendored CSP spec files keep their upstream Apache-2.0 license, see [spec/README.md](spec/README.md).
