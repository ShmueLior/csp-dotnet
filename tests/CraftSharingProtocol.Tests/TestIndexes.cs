using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests;

/// <summary>Builds small Craft index and tombstone documents for lifecycle and state tests.</summary>
internal static class TestIndexes
{
    public const string StoreText = "csp+https://github.com/alice/work";
    public const string IdText = "craft_4z3gq4mysx9j79mr9dby5grfgq";
    public const string Digest1 = "sha256:78c66660cd1298ce8429b88ce8d494730f3ee41952d9c3db01e71cec66ea3712";
    public const string Digest2 = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    public const string Day21 = "2026-09-21T13:07:00.000Z";
    public const string Day22 = "2026-09-22T13:07:00.000Z";
    public const string Day23 = "2026-09-23T13:07:00.000Z";

    public static StoreUri Store { get; } = StoreUri.Parse(StoreText);

    public static CraftId Id { get; } = CraftId.Parse(IdText);

    public static RevisionDigest D1 { get; } = RevisionDigest.Parse(Digest1);

    public static RevisionDigest D2 { get; } = RevisionDigest.Parse(Digest2);

    public static JsonObject Publication(string by = "github.com/alice") => new()
    {
        ["published_at"] = Day21,
        ["by"] = by,
    };

    public static JsonObject Marker(string at, params string[] replacedBy)
    {
        var state = new JsonObject { ["at"] = at, ["by"] = "github.com/alice", ["reason"] = "Retired" };
        if (replacedBy.Length > 0)
        {
            state["replaced_by"] = new JsonArray(replacedBy.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray());
        }

        return state;
    }

    public static JsonObject Deleted(string at) => new() { ["at"] = at, ["by"] = "github.com/alice", ["reason"] = "Removed" };

    /// <summary>An index with revision 1 as the default. <paramref name="configure"/> may change the revisions or the index.</summary>
    public static CraftIndex Index(string updatedAt, Action<JsonObject>? configure = null, string defaultDigest = Digest1)
    {
        var json = new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["id"] = IdText,
            ["default_revision_digest"] = defaultDigest,
            ["updated_at"] = updatedAt,
            ["revisions"] = new JsonObject { [Digest1] = Publication() },
        };
        configure?.Invoke(json);
        return CraftIndex.Parse(json);
    }

    public static JsonObject Revision(this JsonObject index, string digest) => (JsonObject)index["revisions"]![digest]!;

    public static CraftTombstone Tombstone(string at) => CraftTombstone.Parse(new JsonObject
    {
        ["csp_spec"] = "0.19.0",
        ["id"] = IdText,
        ["updated_at"] = at,
        ["deleted"] = Deleted(at),
    });
}
