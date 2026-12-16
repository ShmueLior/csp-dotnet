using System.Text.Json;
using System.Text.Json.Nodes;

namespace CraftSharingProtocol.Model;

/// <summary>
/// A flat attribute map recording the runtime of a provenance event or the conditions of an evidence entry
/// (<c>evidence.schema.json#/$defs/Environment</c>, data-model 4.3).
/// </summary>
/// <remarks>Unknown attributes are kept and have no defined meaning; read them through <see cref="ToJsonObject"/>.</remarks>
public sealed class MetadataEnvironment
{
    private static readonly string[] _definedAttributes =
    [
        "csp.client.name", "csp.client.version", "csp.agent_host.name", "csp.agent_host.version", "gen_ai.agent.name",
        "gen_ai.agent.version", "gen_ai.provider.name", "gen_ai.response.model", "gen_ai.request.reasoning.level",
        "os.type", "os.version", "host.arch", "process.runtime.name", "process.runtime.version",
    ];

    private readonly JsonObject _json;

    private MetadataEnvironment(JsonObject json) => _json = json;

    /// <summary>The <c>csp.client.name</c> attribute, if present.</summary>
    public string? ClientName => GetString("csp.client.name");

    /// <summary>The <c>csp.client.version</c> attribute, if present.</summary>
    public string? ClientVersion => GetString("csp.client.version");

    /// <summary>Returns a defined string attribute.</summary>
    /// <param name="name">The attribute name.</param>
    /// <returns>The value, or <see langword="null"/> when absent or not a string.</returns>
    public string? GetString(string name) =>
        _json.TryGetPropertyValue(name, out var node) && node is JsonValue value && value.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : null;

    /// <summary>Returns a copy of the attributes as a JSON object.</summary>
    /// <returns>A deep copy.</returns>
    public JsonObject ToJsonObject() => (JsonObject)_json.DeepClone();

    internal static bool SameAs(MetadataEnvironment? left, MetadataEnvironment? right) =>
        left is null || right is null ? left is null && right is null : JsonNode.DeepEquals(left._json, right._json);

    /// <summary>Reads an environment. <paramref name="provenanceEvent"/> additionally requires the client name and version.</summary>
    internal static MetadataEnvironment? Read(JsonNode? node, string pointer, ResourceReader reader, bool provenanceEvent)
    {
        const string Rule = Rules.Environment;
        if (reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        if (obj.Count == 0)
        {
            reader.Fail(Rule, pointer, "Must have at least one member.");
        }

        if (provenanceEvent)
        {
            foreach (var required in new[] { "csp.client.name", "csp.client.version" })
            {
                if (!obj.ContainsKey(required))
                {
                    reader.Fail(Rules.Provenance, ResourceReader.Pointer(pointer, required), $"'{required}' is required in a provenance environment.");
                }
            }
        }

        var meaningful = false;
        foreach (var (name, value) in obj)
        {
            var valuePointer = ResourceReader.Pointer(pointer, name);
            if (name.Length == 0)
            {
                reader.Fail(Rule, valuePointer, "Attribute names are non-empty.");
            }
            else if (Array.IndexOf(_definedAttributes, name) >= 0)
            {
                var text = reader.AsString(value, valuePointer, Rule);
                if (name == "csp.client.name" && text is { Length: 0 })
                {
                    reader.Fail(Rule, valuePointer, "Must be a non-empty string.");
                }

                meaningful |= !string.IsNullOrEmpty(text);
            }
            else if (IsAttributeValue(value))
            {
                meaningful |= IsMeaningful(value);
            }
            else
            {
                reader.Fail(Rule, valuePointer, "Must be a string, a boolean, a number, or an array of one of those types.");
            }
        }

        if (obj.Count > 0 && !meaningful && reader.Errors.Count == before)
        {
            reader.Fail(Rule, pointer, "Must have a member with a non-empty string, a boolean, a number or a non-empty array.");
        }

        return reader.Errors.Count == before ? new MetadataEnvironment(obj) : null;
    }

    private static bool IsAttributeValue(JsonNode? value)
    {
        switch (value?.GetValueKind())
        {
            case JsonValueKind.String or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number:
                return true;
            case JsonValueKind.Array:
                var items = value.AsArray();
                return items.Count == 0 || items.All(item => Kind(item) == Kind(items[0]) && Kind(item) is JsonValueKind.String or JsonValueKind.True or JsonValueKind.Number);
            default:
                return false;
        }
    }

    private static bool IsMeaningful(JsonNode? value) => value!.GetValueKind() switch
    {
        JsonValueKind.String => value.GetValue<string>().Length > 0,
        JsonValueKind.Array => value.AsArray().Count > 0,
        _ => true,
    };

    // Booleans share one kind here: an array of booleans may mix true and false.
    private static JsonValueKind? Kind(JsonNode? node) => node?.GetValueKind() == JsonValueKind.False ? JsonValueKind.True : node?.GetValueKind();
}
