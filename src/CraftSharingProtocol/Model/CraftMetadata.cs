using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Model;

/// <summary>
/// Validated Craft metadata (the <c>CRAFT.md</c> frontmatter, data-model 3.2), limited to a fail-closed subset.
/// </summary>
/// <remarks>
/// <para>
/// The required fields are typed and validated, as are <c>applicability_contexts</c>, <c>exclusion_contexts</c>
/// and <c>tags</c>. The other defined fields (<c>preferences</c>, <c>effort</c>, <c>evidence</c>, <c>funding</c>,
/// <c>related_crafts</c>, <c>extensions</c>) are not understood by this version, so metadata that contains
/// them is rejected with the rule reference and pointer rather than accepted unchecked.
/// </para>
/// <para>
/// Unknown top-level keys are accepted and kept, as data-model 3.2 requires, but have no defined meaning:
/// do not present them to an agent. <see cref="UnknownKeyCount"/> tells how many were withheld.
/// </para>
/// </remarks>
public sealed class CraftMetadata
{
    private const string Resource = "craft metadata";
    private const string Rule = Rules.CraftMetadata;

    private static readonly string[] _definedKinds = ["insight", "failure", "procedure", "intention", "note"];

    private static readonly (string Name, string Rule)[] _unsupportedFields =
    [
        ("preferences", "data-model.md#preferences"),
        ("effort", "data-model.md#effort"),
        ("evidence", "data-model.md#evidence"),
        ("funding", "data-model.md#funding"),
        ("related_crafts", "data-model.md#related-crafts"),
        ("extensions", "data-model.md#extensions"),
    ];

    private static readonly string[] _knownFields =
        ["csp_spec", "id", "kinds", "name", "description", "applicability_contexts", "exclusion_contexts", "tags", "provenance", .. _unsupportedFields.Select(f => f.Name)];

    private readonly JsonObject _json;

    private CraftMetadata(JsonObject json, string specVersion, CraftId id, IReadOnlyList<string> kinds, string name, string description, IReadOnlyList<string> applicabilityContexts, IReadOnlyList<string> exclusionContexts, IReadOnlyList<string> tags, IReadOnlyList<ProvenanceEvent> provenance, int unknownKeyCount)
    {
        _json = json;
        SpecVersion = specVersion;
        Id = id;
        Kinds = kinds;
        Name = name;
        Description = description;
        ApplicabilityContexts = applicabilityContexts;
        ExclusionContexts = exclusionContexts;
        Tags = tags;
        Provenance = provenance;
        UnknownKeyCount = unknownKeyCount;
    }

    /// <summary>The <c>csp_spec</c> value.</summary>
    public string SpecVersion { get; }

    /// <summary>The stable Craft ID.</summary>
    public CraftId Id { get; }

    /// <summary>Semantic roles of the content: defined kinds or extension keys.</summary>
    public IReadOnlyList<string> Kinds { get; }

    /// <summary>Display name of the Craft in this revision.</summary>
    public string Name { get; }

    /// <summary>Single-line summary of what the Craft provides.</summary>
    public string Description { get; }

    /// <summary>Situations in which the Craft is likely useful. Empty when absent.</summary>
    public IReadOnlyList<string> ApplicabilityContexts { get; }

    /// <summary>Situations in which the Craft looks relevant but is wrong or harmful. Empty when absent.</summary>
    public IReadOnlyList<string> ExclusionContexts { get; }

    /// <summary>Topic tags, in order. Empty when absent.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>Creation and revision events, oldest first. The first is <c>created</c>; later ones are <c>revised</c>.</summary>
    public IReadOnlyList<ProvenanceEvent> Provenance { get; }

    /// <summary>The number of unknown top-level keys, kept in <see cref="ToJsonObject"/> but withheld from typed access.</summary>
    public int UnknownKeyCount { get; }

    /// <summary>Validates Craft metadata.</summary>
    /// <param name="json">The frontmatter mapping as a JSON object.</param>
    /// <returns>The metadata.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule or uses a field this version does not support.</exception>
    public static CraftMetadata Parse(JsonObject json) => ResourceParser.Parse(json, Resource, Read);

    /// <summary>Tries to validate Craft metadata.</summary>
    /// <param name="json">The frontmatter mapping as a JSON object.</param>
    /// <param name="result">The metadata, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is valid metadata within the supported subset.</returns>
    public static bool TryParse(JsonObject json, [NotNullWhen(true)] out CraftMetadata? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, Read, out result, out errors);

    /// <summary>Returns a copy of the validated JSON object, including unknown top-level keys.</summary>
    /// <returns>A deep copy.</returns>
    public JsonObject ToJsonObject() => (JsonObject)_json.DeepClone();

    private static CraftMetadata? Read(JsonObject json, ResourceReader reader)
    {
        var spec = reader.GetSpecVersion(json);
        var id = reader.GetCraftId(json, "id", string.Empty, Rule);
        var kinds = ReadKinds(json, reader);
        var name = reader.GetString(json, "name", string.Empty, Rules.Names, check: Lexical.IsCraftName, expected: "a craft-name such as api-clients__retry-with-backoff");
        var description = reader.GetString(json, "description", string.Empty, Rules.Descriptions, check: Lexical.IsDescription, expected: "a single line of 1 to 1024 characters");
        var applicability = ReadContexts(json, "applicability_contexts", 1, reader);
        var exclusion = ReadContexts(json, "exclusion_contexts", 0, reader);
        var tags = json.ContainsKey("tags") ? reader.GetTags(json, "tags", string.Empty, required: false) : [];
        var provenance = ReadProvenance(json, reader);

        foreach (var (field, rule) in _unsupportedFields)
        {
            if (json.ContainsKey(field))
            {
                reader.Fail(rule, "/" + field, $"'{field}' is not supported by this version of the SDK, so the metadata is rejected rather than accepted unchecked.");
            }
        }

        var unknown = json.Count(member => Array.IndexOf(_knownFields, member.Key) < 0);
        return reader.IsValid && spec is not null && id is { } craftId && kinds is not null && name is not null && description is not null
            && applicability is not null && exclusion is not null && tags is not null && provenance is not null
            ? new CraftMetadata(json, spec, craftId, kinds, name, description, applicability, exclusion, tags, provenance, unknown)
            : null;
    }

    private static IReadOnlyList<string>? ReadKinds(JsonObject json, ResourceReader reader)
    {
        if (!reader.TryGet(json, "kinds", string.Empty, Rules.Kinds, required: true, out var node, out var pointer))
        {
            return null;
        }

        var kinds = reader.AsStringArray(node, pointer, Rules.Kinds, 1, int.MaxValue,
            k => Array.IndexOf(_definedKinds, k) >= 0 || Lexical.IsExtensionKey(k), "a defined kind or an extension key");
        if (kinds is not null && kinds.Contains("intention") && kinds.Count != 1)
        {
            reader.Fail(Rules.Intentions, pointer, "An intention Craft has the single kind 'intention'.");
            return null;
        }

        return kinds;
    }

    private static IReadOnlyList<string>? ReadContexts(JsonObject json, string name, int minItems, ResourceReader reader)
    {
        if (!reader.TryGet(json, name, string.Empty, Rules.Contexts, required: false, out var node, out var pointer))
        {
            return [];
        }

        return reader.AsStringArray(node, pointer, Rules.Contexts, minItems, 32, s => Lexical.HasLength(s, 1, 512), "a string of 1 to 512 characters");
    }

    private static List<ProvenanceEvent>? ReadProvenance(JsonObject json, ResourceReader reader)
    {
        const string ProvenanceRule = Rules.Provenance;
        if (!reader.TryGet(json, "provenance", string.Empty, ProvenanceRule, required: true, out var node, out var pointer)
            || reader.AsArray(node, pointer, ProvenanceRule, minItems: 1) is not { Count: > 0 } array)
        {
            return null;
        }

        var events = new List<ProvenanceEvent>(array.Count);
        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = pointer + "/" + i.ToString(CultureInfo.InvariantCulture);
            if (reader.AsObject(array[i], itemPointer, ProvenanceRule) is not { } item)
            {
                continue;
            }

            reader.RejectUnknown(item, itemPointer, ProvenanceRule, "action", "at", "by", "parent", "environment");
            var expectedAction = i == 0 ? "created" : "revised";
            var action = reader.GetString(item, "action", itemPointer, ProvenanceRule, check: a => a == expectedAction,
                expected: i == 0 ? "'created' for the first event" : "'revised' for every later event");
            var at = reader.GetTimestamp(item, "at", itemPointer, ProvenanceRule);
            var by = reader.GetUserUri(item, "by", itemPointer, ProvenanceRule);
            RevisionDigest? parent = null;
            if (i == 0 && item.ContainsKey("parent"))
            {
                reader.Fail(ProvenanceRule, itemPointer + "/parent", "A created event has no parent.");
            }
            else if (i > 0)
            {
                parent = reader.GetDigest(item, "parent", itemPointer, ProvenanceRule);
            }

            if (reader.TryGet(item, "environment", itemPointer, ProvenanceRule, required: true, out var environment, out var environmentPointer))
            {
                ReadEnvironment(environment, environmentPointer, reader);
            }

            if (action is not null && at is { } time && by is not null)
            {
                events.Add(new ProvenanceEvent(action, time, by, parent));
            }
        }

        return events.Count == array.Count ? events : null;
    }

    // evidence.schema.json#/$defs/Environment plus the client fields provenance requires.
    private static void ReadEnvironment(JsonNode? node, string pointer, ResourceReader reader)
    {
        const string Rule = Rules.Environment;
        if (reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return;
        }

        reader.GetString(obj, "csp.client.name", pointer, Rules.Provenance, check: s => s.Length > 0, expected: "a non-empty string");
        reader.GetString(obj, "csp.client.version", pointer, Rules.Provenance);
        foreach (var (name, value) in obj)
        {
            var valuePointer = ResourceReader.Pointer(pointer, name);
            if (name.Length == 0)
            {
                reader.Fail(Rule, valuePointer, "Attribute names are non-empty.");
            }
            else if (IsDefinedAttribute(name))
            {
                if (name is not ("csp.client.name" or "csp.client.version"))
                {
                    reader.AsString(value, valuePointer, Rule);
                }

                continue;
            }

            if (!IsAttributeValue(value))
            {
                reader.Fail(Rule, valuePointer, "Must be a non-empty string, a boolean, a number, or a non-empty array of one of those types.");
            }
        }
    }

    private static bool IsDefinedAttribute(string name) => name is "csp.client.name" or "csp.client.version" or "csp.agent_host.name"
        or "csp.agent_host.version" or "gen_ai.agent.name" or "gen_ai.agent.version" or "gen_ai.provider.name" or "gen_ai.response.model"
        or "gen_ai.request.reasoning.level" or "os.type" or "os.version" or "host.arch" or "process.runtime.name" or "process.runtime.version";

    private static bool IsAttributeValue(JsonNode? value)
    {
        switch (value?.GetValueKind())
        {
            case JsonValueKind.String:
                return value.GetValue<string>().Length > 0;
            case JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number:
                return true;
            case JsonValueKind.Array:
                var items = value.AsArray();
                if (items.Count == 0)
                {
                    return false;
                }

                var kind = Normalize(items[0]?.GetValueKind());
                return kind is JsonValueKind.String or JsonValueKind.True or JsonValueKind.Number
                    && items.All(item => Normalize(item?.GetValueKind()) == kind);
            default:
                return false;
        }

        static JsonValueKind? Normalize(JsonValueKind? kind) => kind == JsonValueKind.False ? JsonValueKind.True : kind;
    }
}

/// <summary>
/// One provenance event of Craft metadata (<c>craft_metadata.schema.json#/$defs/Provenance</c>).
/// </summary>
public sealed class ProvenanceEvent
{
    internal ProvenanceEvent(string action, Timestamp at, string by, RevisionDigest? parent)
    {
        Action = action;
        At = at;
        By = by;
        Parent = parent;
    }

    /// <summary><c>created</c> or <c>revised</c>.</summary>
    public string Action { get; }

    /// <summary>When the action happened.</summary>
    public Timestamp At { get; }

    /// <summary>The UserUri of the actor.</summary>
    public string By { get; }

    /// <summary>The revision a revised event was made from; <see langword="null"/> for the created event.</summary>
    public RevisionDigest? Parent { get; }
}
