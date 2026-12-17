using System.Security.Cryptography;
using System.Text.Json.Nodes;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Tests.FileStore;

/// <summary>Writes a store in the standard <c>.csp_store/</c> file representation with matching digests.</summary>
internal sealed class StoreBuilder
{
    public const string Day1 = "2026-09-01T09:00:00.000Z";
    public const string Day2 = "2026-09-02T09:00:00.000Z";
    public const string Day3 = "2026-09-03T09:00:00.000Z";

    public StoreBuilder(string folder, string? uri = null)
    {
        Folder = folder;
        Root = Path.Combine(folder, FileCraftStore.StoreDirectory);
        Directory.CreateDirectory(Root);
        Uri = uri ?? FileCraftStore.GetStoreUri(folder).Value;
        WriteJson("csp_store.json", new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["uri"] = Uri,
            ["name"] = "sample-store",
            ["description"] = "A small store for tests.",
            ["guidelines"] = "Keep crafts short.",
            ["tags"] = new JsonArray("testing"),
            ["curator"] = new JsonObject { ["uri"] = "github.com/alice" },
        });
    }

    public string Folder { get; }

    public string Root { get; }

    public string Uri { get; }

    public static JsonObject Metadata(CraftId id, string name, string description, string[]? contexts = null, string[]? tags = null, string[]? by = null, string kind = "procedure", string[]? exclusions = null)
    {
        var provenance = new JsonArray();
        var first = true;
        foreach (var author in by ?? ["github.com/alice"])
        {
            provenance.Add(new JsonObject
            {
                ["action"] = first ? "created" : "revised",
                ["at"] = Day1,
                ["by"] = author,
                ["environment"] = new JsonObject { ["csp.client.name"] = "sdk", ["csp.client.version"] = "0.1.0" },
            });
            if (!first)
            {
                ((JsonObject)provenance[^1]!)["parent"] = "sha256:" + new string('b', 64);
            }

            first = false;
        }

        var metadata = new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["id"] = id.Value,
            ["name"] = name,
            ["description"] = description,
            ["kinds"] = new JsonArray(kind),
            ["applicability_contexts"] = Array(contexts ?? ["General use"]),
        };
        if (exclusions is not null)
        {
            metadata["exclusion_contexts"] = Array(exclusions);
        }

        if (tags is not null)
        {
            metadata["tags"] = Array(tags);
        }

        metadata["provenance"] = provenance;
        return metadata;
    }

    /// <summary>Writes a revision and returns its digest.</summary>
    public RevisionDigest Revision(CraftId id, JsonObject metadata, string body = "Do the thing.\n")
    {
        var document = CanonicalCraftDocument.Encode(metadata, body);
        var manifest = CanonicalJson.Serialize(new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["craft_document"] = new JsonObject { ["sha256"] = Hex(document), ["size"] = document.Length },
        });
        var digest = RevisionDigest.Parse("sha256:" + Hex(manifest));
        var prefix = $"crafts/{id}/revisions/{digest.Hex}/";
        WriteBytes(prefix + "craft_manifest.json", manifest);
        WriteBytes(prefix + "CRAFT.md", document);
        return digest;
    }

    public static JsonObject Index(CraftId id, RevisionDigest defaultDigest, string updatedAt = Day1, params RevisionDigest[] others)
    {
        var revisions = new JsonObject { [defaultDigest.Value] = Publication() };
        foreach (var other in others)
        {
            revisions[other.Value] = Publication();
        }

        return new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["id"] = id.Value,
            ["default_revision_digest"] = defaultDigest.Value,
            ["updated_at"] = updatedAt,
            ["revisions"] = revisions,
        };
    }

    public static JsonObject Publication() => new() { ["published_at"] = Day1, ["by"] = "github.com/alice" };

    public static JsonObject Marker(string reason) => new() { ["at"] = Day2, ["by"] = "github.com/alice", ["reason"] = reason };

    public static JsonObject Tombstone(CraftId id) => new()
    {
        ["csp_spec"] = "0.19.0",
        ["id"] = id.Value,
        ["updated_at"] = Day3,
        ["deleted"] = new JsonObject { ["at"] = Day3, ["by"] = "github.com/alice", ["reason"] = "Removed by the publisher" },
    };

    public void WriteIndex(CraftId id, JsonObject index) => WriteJson($"crafts/{id}/craft_index.json", index);

    public void WriteJson(string path, JsonObject json) => WriteBytes(path, CanonicalJson.Serialize(json));

    public void WriteBytes(string path, byte[] bytes)
    {
        var full = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }

    public string PathOf(string path) => Path.Combine(Root, path);

    private static JsonArray Array(string[] values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v))]);

    private static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
