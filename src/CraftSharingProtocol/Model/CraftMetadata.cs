using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Model;

/// <summary>
/// Validated Craft metadata (the <c>CRAFT.md</c> frontmatter, data-model 3.2) with typed fields and rule and
/// JSON Pointer errors. Implements <c>craft_metadata.schema.json</c> and the semantic rules the schema cannot express.
/// </summary>
/// <remarks>
/// <para>
/// Unknown top-level keys are accepted and kept, as data-model 3.2 requires, but have no defined meaning:
/// do not present them to an agent. <see cref="UnknownKeyCount"/> tells how many were withheld. Unknown keys
/// inside defined fields are rejected.
/// </para>
/// <para>
/// <see cref="Parse(JsonObject)"/> accepts local metadata. <see cref="ParsePublished(JsonObject)"/> also applies
/// the publication boundaries of <c>craft_metadata_published.schema.json</c>.
/// </para>
/// </remarks>
public sealed class CraftMetadata
{
    private const string Resource = "craft metadata";
    private const string Rule = Rules.CraftMetadata;

    private static readonly string[] _definedKinds = ["insight", "failure", "procedure", "intention", "note"];

    private static readonly string[] _knownFields =
    [
        "csp_spec", "id", "kinds", "name", "description", "applicability_contexts", "exclusion_contexts", "tags", "provenance",
        "preferences", "effort", "evidence", "funding", "related_crafts", "extensions",
    ];

    private readonly JsonObject _json;

    private CraftMetadata(JsonObject json, string specVersion, CraftId id, IReadOnlyList<string> kinds, string name, string description, IReadOnlyList<string> applicabilityContexts, IReadOnlyList<string> exclusionContexts, IReadOnlyList<string> tags, IReadOnlyList<ProvenanceEvent> provenance, Fields fields, int unknownKeyCount)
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
        Preferences = fields.Preferences;
        Effort = fields.Effort;
        Evidence = fields.Evidence;
        Funding = fields.Funding;
        RelatedCrafts = fields.RelatedCrafts;
        Extensions = fields.Extensions;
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

    /// <summary>Locally supplied values content references through <c>csp_pref</c> tokens. Empty when absent.</summary>
    public IReadOnlyList<Preference> Preferences { get; }

    /// <summary>Cumulative effort of this revision, or <see langword="null"/> when unknown. Do not sum it across revisions.</summary>
    public CraftEffort? Effort { get; }

    /// <summary>Supporting sources, observations and validation results selected for this revision. Empty when absent.</summary>
    public IReadOnlyList<EvidenceEntry> Evidence { get; }

    /// <summary>
    /// The distinct <c>file</c> evidence reference paths, in order. Each must name a manifest-listed file of the owning
    /// revision: metadata alone cannot decide that, so the revision verifier checks the membership.
    /// </summary>
    public IReadOnlyList<string> EvidenceFilePaths =>
        [.. Evidence.SelectMany(e => e.References).Where(r => r.Type == "file").Select(r => r.Value).Distinct(StringComparer.Ordinal)];

    /// <summary>Support destinations for the creator. Empty when absent.</summary>
    public IReadOnlyList<FundingLink> Funding { get; }

    /// <summary>Addresses of related Crafts. Declares no dependency. Empty when absent.</summary>
    public IReadOnlyList<CraftUri> RelatedCrafts { get; }

    /// <summary>Developer-defined entries by extension key. Empty when absent.</summary>
    public IReadOnlyDictionary<string, ExtensionEntry> Extensions { get; }

    /// <summary>The number of unknown top-level keys, kept in <see cref="ToJsonObject"/> but withheld from typed access.</summary>
    public int UnknownKeyCount { get; }

    /// <summary>Validates local Craft metadata.</summary>
    /// <param name="json">The frontmatter mapping as a JSON object.</param>
    /// <returns>The metadata.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule.</exception>
    public static CraftMetadata Parse(JsonObject json) => ResourceParser.Parse(json, Resource, (j, r) => Read(j, r, published: false));

    /// <summary>Tries to validate local Craft metadata.</summary>
    /// <param name="json">The frontmatter mapping as a JSON object.</param>
    /// <param name="result">The metadata, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is valid metadata.</returns>
    public static bool TryParse(JsonObject json, [NotNullWhen(true)] out CraftMetadata? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, (j, r) => Read(j, r, published: false), out result, out errors);

    /// <summary>Validates Craft metadata accepted for publication.</summary>
    /// <remarks>
    /// Adds the publication boundaries: no <c>effort.sources</c>, and <c>allowed_audience</c> on every evidence and extension entry.
    /// This does not establish that content is sanitized.
    /// </remarks>
    /// <param name="json">The frontmatter mapping as a JSON object.</param>
    /// <returns>The metadata.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule.</exception>
    public static CraftMetadata ParsePublished(JsonObject json) => ResourceParser.Parse(json, Resource, (j, r) => Read(j, r, published: true));

    /// <summary>Tries to validate Craft metadata accepted for publication.</summary>
    /// <param name="json">The frontmatter mapping as a JSON object.</param>
    /// <param name="result">The metadata, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is valid published metadata.</returns>
    public static bool TryParsePublished(JsonObject json, [NotNullWhen(true)] out CraftMetadata? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, (j, r) => Read(j, r, published: true), out result, out errors);

    /// <summary>
    /// Checks that this metadata is a direct revision of <paramref name="parent"/>: the same <c>id</c>, the parent's
    /// provenance kept as an exact prefix, and a following <c>revised</c> event naming <paramref name="parentDigest"/>.
    /// Evidence is selected independently for each revision and is not compared.
    /// </summary>
    /// <param name="parent">The metadata of the revision this one was made from.</param>
    /// <param name="parentDigest">The digest of the parent revision.</param>
    /// <returns>The violations; empty when the ancestry holds. An unavailable parent stays an unverified claim.</returns>
    public IReadOnlyList<ValidationError> CheckAncestry(CraftMetadata parent, RevisionDigest parentDigest)
    {
        ArgumentNullException.ThrowIfNull(parent);
        var errors = new List<ValidationError>();
        if (Id != parent.Id)
        {
            errors.Add(new ValidationError(Rules.Provenance, "/id", "A revision keeps the 'id' of its parent."));
        }

        if (Provenance.Count <= parent.Provenance.Count)
        {
            errors.Add(new ValidationError(Rules.Provenance, "/provenance", "A revision appends a 'revised' event to its parent's provenance."));
            return errors;
        }

        for (var i = 0; i < parent.Provenance.Count; i++)
        {
            if (!Provenance[i].SameAs(parent.Provenance[i]))
            {
                errors.Add(new ValidationError(Rules.Provenance, "/provenance/" + i.ToString(CultureInfo.InvariantCulture), "Earlier provenance entries are kept unchanged."));
            }
        }

        var appended = Provenance[parent.Provenance.Count];
        if (appended.Parent != parentDigest)
        {
            errors.Add(new ValidationError(Rules.Provenance, "/provenance/" + parent.Provenance.Count.ToString(CultureInfo.InvariantCulture) + "/parent", "The first appended event must name the parent revision's digest."));
        }

        return errors;
    }

    /// <summary>Returns a copy of the validated JSON object, including unknown top-level keys.</summary>
    /// <returns>A deep copy.</returns>
    public JsonObject ToJsonObject() => (JsonObject)_json.DeepClone();

    private static CraftMetadata? Read(JsonObject json, ResourceReader reader, bool published)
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

        var fields = ReadFields(json, reader, published);
        var unknown = json.Count(member => Array.IndexOf(_knownFields, member.Key) < 0);
        return reader.IsValid && spec is not null && id is { } craftId && kinds is not null && name is not null && description is not null
            && applicability is not null && exclusion is not null && tags is not null && provenance is not null
            ? new CraftMetadata(json, spec, craftId, kinds, name, description, applicability, exclusion, tags, provenance, fields, unknown)
            : null;
    }

    private static Fields ReadFields(JsonObject json, ResourceReader reader, bool published)
    {
        var preferences = reader.TryGet(json, "preferences", string.Empty, Rules.Preferences, required: false, out var node, out var pointer)
            ? Preference.ReadList(node, pointer, reader)
            : [];
        var effort = reader.TryGet(json, "effort", string.Empty, Rules.Effort, required: false, out node, out pointer)
            ? CraftEffort.Read(node, pointer, reader, published)
            : null;
        var evidence = reader.TryGet(json, "evidence", string.Empty, Rules.Evidence, required: false, out node, out pointer)
            ? EvidenceEntry.ReadList(node, pointer, reader, inMetadata: true, published)
            : [];
        var funding = reader.TryGet(json, "funding", string.Empty, Rules.Funding, required: false, out node, out pointer)
            ? FundingLink.ReadList(node, pointer, reader)
            : [];
        var related = ReadRelatedCrafts(json, reader);
        var extensions = reader.TryGet(json, "extensions", string.Empty, Rules.Extensions, required: false, out node, out pointer)
            ? ExtensionEntry.ReadMap(node, pointer, reader, published)
            : [];
        return new Fields(preferences, effort, evidence, funding, related, extensions);
    }

    private static List<CraftUri> ReadRelatedCrafts(JsonObject json, ResourceReader reader)
    {
        var list = new List<CraftUri>();
        if (!reader.TryGet(json, "related_crafts", string.Empty, Rules.RelatedCrafts, required: false, out var node, out var pointer)
            || reader.AsArray(node, pointer, Rules.RelatedCrafts) is not { } array)
        {
            return list;
        }

        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = ResourceReader.ItemPointer(pointer, i);
            if (ReadRelatedCraft(array[i], itemPointer, reader) is { } uri)
            {
                list.Add(uri);
            }
        }

        return list;
    }

    internal static CraftUri? ReadRelatedCraft(JsonNode? node, string pointer, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, Rules.RelatedCrafts) is not { } item)
        {
            return null;
        }

        reader.RejectUnknown(item, pointer, Rules.RelatedCrafts, "uri");
        return reader.TryGet(item, "uri", pointer, Rules.RelatedCrafts, required: true, out var uriNode, out var uriPointer)
            ? reader.AsCraftUri(uriNode, uriPointer, Rules.RelatedCrafts)
            : null;
    }

    private sealed record Fields(
        IReadOnlyList<Preference> Preferences,
        CraftEffort? Effort,
        IReadOnlyList<EvidenceEntry> Evidence,
        IReadOnlyList<FundingLink> Funding,
        IReadOnlyList<CraftUri> RelatedCrafts,
        IReadOnlyDictionary<string, ExtensionEntry> Extensions);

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

            MetadataEnvironment? environment = null;
            if (reader.TryGet(item, "environment", itemPointer, ProvenanceRule, required: true, out var environmentNode, out var environmentPointer))
            {
                environment = MetadataEnvironment.Read(environmentNode, environmentPointer, reader, provenanceEvent: true);
            }

            if (events.Count > 0 && at is { } later && later.Instant < events[^1].At.Instant)
            {
                reader.Fail(ProvenanceRule, ResourceReader.Pointer(itemPointer, "at"), "Provenance entries must be chronological.");
            }

            if (action is not null && at is { } time && by is not null && environment is not null)
            {
                events.Add(new ProvenanceEvent(action, time, by, parent, environment));
            }
        }

        return events.Count == array.Count ? events : null;
    }
}

/// <summary>
/// One provenance event of Craft metadata (<c>craft_metadata.schema.json#/$defs/Provenance</c>).
/// </summary>
public sealed class ProvenanceEvent
{
    internal ProvenanceEvent(string action, Timestamp at, string by, RevisionDigest? parent, MetadataEnvironment environment)
    {
        Action = action;
        At = at;
        By = by;
        Parent = parent;
        Environment = environment;
    }

    /// <summary><c>created</c> or <c>revised</c>.</summary>
    public string Action { get; }

    /// <summary>When the action happened.</summary>
    public Timestamp At { get; }

    /// <summary>The UserUri of the actor.</summary>
    public string By { get; }

    /// <summary>The revision a revised event was made from; <see langword="null"/> for the created event.</summary>
    public RevisionDigest? Parent { get; }

    /// <summary>The runtime that performed the action. Always has the client name and version.</summary>
    public MetadataEnvironment Environment { get; }

    internal bool SameAs(ProvenanceEvent other) =>
        Action == other.Action && At == other.At && By == other.By && Parent == other.Parent && MetadataEnvironment.SameAs(Environment, other.Environment);
}
