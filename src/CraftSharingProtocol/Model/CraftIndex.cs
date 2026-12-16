using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Model;

/// <summary>
/// A validated Craft index (<c>craft_index.json</c>, data-model 6.1): the store's publication and lifecycle state for one Craft.
/// </summary>
/// <remarks>
/// Checks the schema and the rules that need only this entry: the default revision is a listed revision and is not
/// deleted. Monotonic <c>updated_at</c>, identity binding and successor rules across entries are lifecycle checks.
/// </remarks>
public sealed class CraftIndex
{
    private const string Resource = "craft index";
    private const string Rule = Rules.CraftIndex;

    private readonly JsonObject _json;

    private CraftIndex(JsonObject json, string specVersion, CraftId id, RevisionDigest defaultRevision, Timestamp updatedAt, CraftLifecycleState? deprecated, IReadOnlyDictionary<RevisionDigest, CraftPublication> revisions)
    {
        _json = json;
        SpecVersion = specVersion;
        Id = id;
        DefaultRevisionDigest = defaultRevision;
        UpdatedAt = updatedAt;
        Deprecated = deprecated;
        Revisions = revisions;
    }

    /// <summary>The <c>csp_spec</c> value.</summary>
    public string SpecVersion { get; }

    /// <summary>The Craft ID.</summary>
    public CraftId Id { get; }

    /// <summary>The revision an unpinned CraftUri selects. Always a key of <see cref="Revisions"/>.</summary>
    public RevisionDigest DefaultRevisionDigest { get; }

    /// <summary>When the store last changed this entry.</summary>
    public Timestamp UpdatedAt { get; }

    /// <summary>The deprecation, if the Craft is deprecated.</summary>
    public CraftLifecycleState? Deprecated { get; }

    /// <summary>Every published revision, keyed by revision digest.</summary>
    public IReadOnlyDictionary<RevisionDigest, CraftPublication> Revisions { get; }

    /// <summary>Validates a Craft index.</summary>
    /// <param name="json">The parsed <c>craft_index.json</c> object.</param>
    /// <returns>The Craft index.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule.</exception>
    public static CraftIndex Parse(JsonObject json) => ResourceParser.Parse(json, Resource, Read);

    /// <summary>Tries to validate a Craft index.</summary>
    /// <param name="json">The parsed <c>craft_index.json</c> object.</param>
    /// <param name="result">The Craft index, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is a valid Craft index.</returns>
    public static bool TryParse(JsonObject json, [NotNullWhen(true)] out CraftIndex? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, Read, out result, out errors);

    /// <summary>Returns a copy of the validated JSON object.</summary>
    /// <returns>A deep copy.</returns>
    public JsonObject ToJsonObject() => (JsonObject)_json.DeepClone();

    private static CraftIndex? Read(JsonObject json, ResourceReader reader)
    {
        reader.RejectUnknown(json, string.Empty, Rule, "csp_spec", "id", "default_revision_digest", "updated_at", "deprecated", "revisions");
        var spec = reader.GetSpecVersion(json);
        var id = reader.GetCraftId(json, "id", string.Empty, Rule);
        var defaultRevision = reader.GetDigest(json, "default_revision_digest", string.Empty, Rule);
        var updatedAt = reader.GetTimestamp(json, "updated_at", string.Empty, Rule);
        CraftLifecycleState? deprecated = null;
        if (reader.TryGet(json, "deprecated", string.Empty, Rule, required: false, out var deprecatedNode, out var deprecatedPointer))
        {
            deprecated = CraftLifecycleState.Read(deprecatedNode, deprecatedPointer, Rule, reader);
        }

        var revisions = ReadRevisions(json, reader);
        if (defaultRevision is { } selected && revisions is not null)
        {
            if (!revisions.TryGetValue(selected, out var publication))
            {
                reader.Fail(Rule, "/default_revision_digest", "The default revision must be a key of revisions.");
            }
            else if (publication.Deleted is not null)
            {
                reader.Fail(Rules.RevisionDeletion, "/default_revision_digest", "The default revision must not be deleted.");
            }
        }

        return reader.IsValid && spec is not null && id is { } craftId && defaultRevision is { } digest && updatedAt is { } updated && revisions is not null
            ? new CraftIndex(json, spec, craftId, digest, updated, deprecated, revisions)
            : null;
    }

    private static Dictionary<RevisionDigest, CraftPublication>? ReadRevisions(JsonObject json, ResourceReader reader)
    {
        if (!reader.TryGet(json, "revisions", string.Empty, Rule, required: true, out var node, out var pointer)
            || reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return null;
        }

        if (obj.Count == 0)
        {
            reader.Fail(Rule, pointer, "A Craft index lists at least one revision.");
            return null;
        }

        var revisions = new Dictionary<RevisionDigest, CraftPublication>();
        foreach (var (key, value) in obj)
        {
            var itemPointer = ResourceReader.Pointer(pointer, key);
            if (!RevisionDigest.TryParse(key, out var digest))
            {
                reader.Fail(Rule, itemPointer, "A revision key must be 'sha256:' followed by 64 lowercase hex digits.");
            }

            if (CraftPublication.Read(value, itemPointer, Rule, reader) is { } publication && digest.Value.Length > 0)
            {
                revisions.Add(digest, publication);
            }
        }

        return revisions.Count == obj.Count ? revisions : null;
    }
}

/// <summary>
/// One published revision in a Craft index (<c>craft_index.schema.json#/$defs/Publication</c>).
/// </summary>
public sealed class CraftPublication
{
    private CraftPublication(Timestamp publishedAt, string by, CraftUri? source, CraftLifecycleState? revoked, CraftDeletion? deleted)
    {
        PublishedAt = publishedAt;
        By = by;
        Source = source;
        Revoked = revoked;
        Deleted = deleted;
    }

    /// <summary>When the store published this revision.</summary>
    public Timestamp PublishedAt { get; }

    /// <summary>The UserUri of the actor that published this revision in this store.</summary>
    public string By { get; }

    /// <summary>The pinned remote revision this publication was copied or derived from, if any.</summary>
    public CraftUri? Source { get; }

    /// <summary>The revocation, if this revision is pulled from use.</summary>
    public CraftLifecycleState? Revoked { get; }

    /// <summary>The deletion, if the store deleted this revision's content. A deleted revision is never revoked.</summary>
    public CraftDeletion? Deleted { get; }

    internal static CraftPublication? Read(JsonNode? node, string pointer, string rule, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, rule) is not { } obj)
        {
            return null;
        }

        reader.RejectUnknown(obj, pointer, rule, "published_at", "by", "source", "revoked", "deleted");
        var publishedAt = reader.GetTimestamp(obj, "published_at", pointer, rule);
        var by = reader.GetUserUri(obj, "by", pointer, rule);
        var valid = true;

        CraftUri? source = null;
        if (reader.TryGet(obj, "source", pointer, rule, required: false, out var sourceNode, out var sourcePointer))
        {
            source = reader.AsCraftUri(sourceNode, sourcePointer, rule);
            if (source is { IsPinned: false })
            {
                reader.Fail(rule, sourcePointer, "A publication source must be a pinned CraftUri.");
            }

            valid &= source is { IsPinned: true };
        }

        CraftLifecycleState? revoked = null;
        if (reader.TryGet(obj, "revoked", pointer, rule, required: false, out var revokedNode, out var revokedPointer))
        {
            revoked = CraftLifecycleState.Read(revokedNode, revokedPointer, rule, reader);
            valid &= revoked is not null;
        }

        CraftDeletion? deleted = null;
        if (reader.TryGet(obj, "deleted", pointer, Rules.RevisionDeletion, required: false, out var deletedNode, out var deletedPointer))
        {
            deleted = CraftDeletion.Read(deletedNode, deletedPointer, Rules.RevisionDeletion, reader);
            valid &= deleted is not null;
            if (obj.ContainsKey("revoked"))
            {
                reader.Fail(Rules.RevisionDeletion, revokedPointer, "A deleted revision has no revoked object.");
                valid = false;
            }
        }

        return valid && publishedAt is { } at && by is not null ? new CraftPublication(at, by, source, revoked, deleted) : null;
    }
}
