using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Validates <c>input.data</c> against <c>input.schema</c> with the SDK's typed validators. Schemas without a typed
/// validator yet are skipped as <c>schema:&lt;file&gt;</c>, for example <c>schema:craft_metadata</c>.
/// </summary>
internal sealed class SchemaHandler : IOperationHandler
{
    private static readonly Dictionary<string, Func<JsonElement, bool>> _validators = new(StringComparer.Ordinal)
    {
        ["craft_manifest.schema.json"] = data => Resource(data, json => CraftManifest.TryParse(json, out _, out _)),
        ["craft_index.schema.json"] = data => Resource(data, json => CraftIndex.TryParse(json, out _, out _)),
        ["craft_tombstone.schema.json"] = data => Resource(data, json => CraftTombstone.TryParse(json, out _, out _)),
        ["store_metadata.schema.json"] = data => Resource(data, json => StoreMetadata.TryParse(json, out _, out _)),
        ["store_metadata.schema.json#/properties/uri"] = data => Text(data, StoreMetadata.IsCanonicalUri),
        ["store_metadata.schema.json#/$defs/Curator/properties/url"] = data => Text(data, Lexical.IsCuratorUrl),
        ["craft_metadata.schema.json"] = data => Resource(data, json => CraftMetadata.TryParse(json, out _, out _)),
        ["craft_metadata_published.schema.json"] = data => Resource(data, json => CraftMetadata.TryParsePublished(json, out _, out _)),
        ["craft_metadata.schema.json#/$defs/Effort"] = data => Node(data, (node, reader) => CraftEffort.Read(node, string.Empty, reader, published: false)),
        ["craft_metadata.schema.json#/$defs/EffortSource"] = data => Node(data, (node, reader) => EffortSource.Read(node, string.Empty, reader)),
        ["craft_metadata.schema.json#/$defs/Funding"] = data => Node(data, (node, reader) => FundingLink.ReadList(node, string.Empty, reader)),
        ["craft_metadata.schema.json#/properties/funding"] = data => Node(data, (node, reader) => FundingLink.ReadList(node, string.Empty, reader)),
        ["craft_metadata.schema.json#/$defs/FundingLink/properties/url"] = data => Text(data, Lexical.IsFundingUrl),
        ["craft_metadata.schema.json#/$defs/ModelIdentity"] = data => Node(data, (node, reader) => ModelIdentity.Read(node, string.Empty, reader)),
        ["craft_metadata.schema.json#/$defs/ModelUsage"] = data => Node(data, (node, reader) => ModelUsage.Read(node, string.Empty, reader)),
        ["craft_metadata.schema.json#/$defs/Preference/properties/key"] = data => Text(data, Lexical.IsPreferenceKey),
        ["craft_metadata.schema.json#/$defs/RelatedCraft"] = data => Node(data, (node, reader) => CraftMetadata.ReadRelatedCraft(node, string.Empty, reader)),
        ["craft_metadata.schema.json#/properties/description"] = data => Text(data, Lexical.IsDescription),
        ["audience.schema.json"] = data => Node(data, (node, reader) => Audience.Read(node, string.Empty, reader)),
        ["evidence.schema.json"] = data => Node(data, (node, reader) => EvidenceEntry.ReadList(node, string.Empty, reader, inMetadata: false, published: false)),
        ["evidence.schema.json#/$defs/Environment"] = data => Node(data, (node, reader) => MetadataEnvironment.Read(node, string.Empty, reader, provenanceEvent: false)),
        ["common.schema.json#/$defs/CraftId"] = data => Text(data, s => CraftId.TryParse(s, out _)),
        ["common.schema.json#/$defs/CraftUri"] = data => Text(data, s => CraftUri.TryParse(s, out _)),
        ["common.schema.json#/$defs/PinnedCraftUri"] = data => Text(data, s => CraftUri.TryParse(s, out var uri) && uri.IsPinned),
        ["common.schema.json#/$defs/UnpinnedCraftUri"] = data => Text(data, s => CraftUri.TryParse(s, out var uri) && !uri.IsPinned),
        ["common.schema.json#/$defs/UserUri"] = data => Text(data, s => UserUri.TryParse(s, out _)),
        ["common.schema.json#/$defs/DiscoveryLimits"] = data => Resource(data, json => DiscoveryLimits.TryParse(json, out _, out _)),
        ["common.schema.json#/$defs/StoreUri"] = data => Text(data, s => StoreUri.TryParse(s, out _)),
        ["common.schema.json#/$defs/DateTime"] = data => Text(data, s => Timestamp.TryParse(s, out _)),
    };

    public string Operation => "schema";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var schema = testCase.Input.GetProperty("schema").GetString()!;
        if (!_validators.TryGetValue(schema, out var validate))
        {
            var file = schema.Split('#')[0].Replace(".schema.json", "", StringComparison.Ordinal);
            return CaseOutcome.Unsupported($"schema:{file}", $"No typed validator for '{schema}' yet.");
        }

        return CaseOutcome.Executed(validate(testCase.Input.GetProperty("data")));
    }

    private static bool Text(JsonElement data, Func<string, bool> validate) =>
        data.ValueKind == JsonValueKind.String && validate(data.GetString()!);

    // A JSON value of any type, read with the internal reader of one schema definition.
    private static bool Node(JsonElement data, Action<JsonNode?, ResourceReader> read)
    {
        var reader = new ResourceReader();
        read(JsonNode.Parse(data.GetRawText()), reader);
        return reader.IsValid;
    }

    private static bool Resource(JsonElement data, Func<JsonObject, bool> validate)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var json = StrictJson.ParseObject(Encoding.UTF8.GetBytes(data.GetRawText()), int.MaxValue);
        return validate(json);
    }
}
