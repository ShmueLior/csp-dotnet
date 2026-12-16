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
