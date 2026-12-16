# csp-dotnet

A .NET SDK and a read-only MCP server for the [Craft Sharing Protocol](https://github.com/craftsharingprotocol/craftsharingprotocol) (CSP), spec 0.19.0.

Status: early development. Nothing is published yet.

## Packages

| Package | What it is |
| --- | --- |
| `CraftSharingProtocol` | SDK library: read, verify and search crafts from CSP stores. |
| `CraftSharingProtocol.Mcp` | `craft-sharing-mcp`, a read-only MCP server (dotnet tool). |

Package versions follow the spec version: `0.19.0-preview.N` for the preview, `0.19.N` from v1.

## Build and test

You need the .NET 10 SDK (see `global.json`) and the .NET 8 runtime for the net8.0 tests.

```bash
dotnet build -c Release
dotnet test --solution CspDotnet.slnx -c Release
```

## Conformance

`tests/CraftSharingProtocol.Conformance` runs the official CSP conformance corpus, vendored under `spec/0.19.0/`. Each case is one test. Operations the SDK does not support yet are reported as skipped, never as passed. See [CLAUDE.md](CLAUDE.md) for how to enable an operation.

## License

Apache-2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE). The vendored CSP spec files keep their upstream Apache-2.0 license, see [spec/README.md](spec/README.md).
