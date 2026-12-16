using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Model;

/// <summary>
/// A validated Craft tombstone (data-model 6.1.1): the record of a deleted Craft that replaces its index.
/// </summary>
public sealed class CraftTombstone
{
    private const string Resource = "craft tombstone";
    private const string Rule = Rules.CraftTombstone;

    private readonly JsonObject _json;

    private CraftTombstone(JsonObject json, string specVersion, CraftId id, Timestamp updatedAt, CraftDeletion deleted)
    {
        _json = json;
        SpecVersion = specVersion;
        Id = id;
        UpdatedAt = updatedAt;
        Deleted = deleted;
    }

    /// <summary>The <c>csp_spec</c> value.</summary>
    public string SpecVersion { get; }

    /// <summary>The ID of the deleted Craft.</summary>
    public CraftId Id { get; }

    /// <summary>When the store deleted the Craft.</summary>
    public Timestamp UpdatedAt { get; }

    /// <summary>Who deleted the Craft, when, and optionally why.</summary>
    public CraftDeletion Deleted { get; }

    /// <summary>Validates a Craft tombstone.</summary>
    /// <param name="json">The parsed tombstone object.</param>
    /// <returns>The tombstone.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule.</exception>
    public static CraftTombstone Parse(JsonObject json) => ResourceParser.Parse(json, Resource, Read);

    /// <summary>Tries to validate a Craft tombstone.</summary>
    /// <param name="json">The parsed tombstone object.</param>
    /// <param name="result">The tombstone, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is a valid tombstone.</returns>
    public static bool TryParse(JsonObject json, [NotNullWhen(true)] out CraftTombstone? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, Read, out result, out errors);

    /// <summary>Returns a copy of the validated JSON object.</summary>
    /// <returns>A deep copy.</returns>
    public JsonObject ToJsonObject() => (JsonObject)_json.DeepClone();

    private static CraftTombstone? Read(JsonObject json, ResourceReader reader)
    {
        reader.RejectUnknown(json, string.Empty, Rule, "csp_spec", "id", "updated_at", "deleted");
        var spec = reader.GetSpecVersion(json);
        var id = reader.GetCraftId(json, "id", string.Empty, Rule);
        var updatedAt = reader.GetTimestamp(json, "updated_at", string.Empty, Rule);
        CraftDeletion? deleted = null;
        if (reader.TryGet(json, "deleted", string.Empty, Rule, required: true, out var node, out var pointer))
        {
            deleted = CraftDeletion.Read(node, pointer, Rule, reader);
        }

        if (deleted is not null && updatedAt is { } updated && deleted.At != updated)
        {
            reader.Fail(Rule, "/deleted/at", "deleted.at must equal updated_at.");
        }

        return reader.IsValid && spec is not null && id is { } craftId && updatedAt is { } at && deleted is not null
            ? new CraftTombstone(json, spec, craftId, at, deleted)
            : null;
    }
}
