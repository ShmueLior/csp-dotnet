using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Model;

/// <summary>
/// One supporting source, observation or validation result of a Craft revision (data-model 4.2).
/// </summary>
/// <remarks>
/// Array position does not establish origin or validity. A <c>file</c> reference names a file of the owning
/// revision: the manifest membership check is the caller's, because the metadata alone cannot decide it.
/// </remarks>
public sealed class EvidenceEntry
{
    private EvidenceEntry(string? kind, Timestamp? at, string? by, IReadOnlyList<EvidenceReference> references, string summary, MetadataEnvironment? environment, string? result, Audience? allowedAudience)
    {
        Kind = kind;
        At = at;
        By = by;
        References = references;
        Summary = summary;
        Environment = environment;
        Result = result;
        AllowedAudience = allowedAudience;
    }

    /// <summary><c>conversation</c>, <c>agent_session</c>, <c>artifact</c> or <c>test</c>; <see langword="null"/> when the source type is unknown.</summary>
    public string? Kind { get; }

    /// <summary>When the observation or validation was recorded, if known.</summary>
    public Timestamp? At { get; }

    /// <summary>The UserUri credited with what the entry contributes, if known.</summary>
    public string? By { get; }

    /// <summary>The supporting sources. Empty when absent.</summary>
    public IReadOnlyList<EvidenceReference> References { get; }

    /// <summary>A concise explanation of what the evidence contributes. Untrusted text.</summary>
    public string Summary { get; }

    /// <summary>The observed environment, if recorded.</summary>
    public MetadataEnvironment? Environment { get; }

    /// <summary><c>success</c> or <c>failure</c>; <see langword="null"/> when no conclusive result is recorded.</summary>
    public string? Result { get; }

    /// <summary>The author-approved audience; <see langword="null"/> keeps the entry local-only.</summary>
    public Audience? AllowedAudience { get; }

    /// <summary>Reads an evidence array (<c>evidence.schema.json</c>).</summary>
    /// <param name="node">The array.</param>
    /// <param name="pointer">Its JSON Pointer.</param>
    /// <param name="reader">The reader collecting errors.</param>
    /// <param name="inMetadata">Apply the extra rules of <c>craft_metadata.schema.json</c> (file references name a file below a directory).</param>
    /// <param name="published">Require <c>allowed_audience</c> on every entry.</param>
    /// <returns>The entries; incomplete when errors were reported.</returns>
    internal static List<EvidenceEntry> ReadList(JsonNode? node, string pointer, ResourceReader reader, bool inMetadata, bool published)
    {
        var entries = new List<EvidenceEntry>();
        if (reader.AsArray(node, pointer, Rules.Evidence, minItems: 1) is not { } array)
        {
            return entries;
        }

        for (var i = 0; i < array.Count; i++)
        {
            if (Read(array[i], ResourceReader.ItemPointer(pointer, i), reader, inMetadata, published) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    private static EvidenceEntry? Read(JsonNode? node, string pointer, ResourceReader reader, bool inMetadata, bool published)
    {
        const string Rule = Rules.Evidence;
        if (reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        reader.RejectUnknown(obj, pointer, Rule, "kind", "at", "by", "references", "summary", "environment", "result", "allowed_audience");
        var kind = reader.GetString(obj, "kind", pointer, Rule, required: false, check: k => k is "conversation" or "agent_session" or "artifact" or "test", expected: "conversation, agent_session, artifact or test");
        var at = reader.GetTimestamp(obj, "at", pointer, Rule, required: false);
        var by = reader.GetUserUri(obj, "by", pointer, Rule, required: false);
        var summary = reader.GetText(obj, "summary", pointer, Rule, 0, 2048);
        var result = reader.GetString(obj, "result", pointer, Rule, required: false, check: r => r is "success" or "failure", expected: "success or failure");

        var references = new List<EvidenceReference>();
        if (reader.TryGet(obj, "references", pointer, Rule, required: false, out var referencesNode, out var referencesPointer)
            && reader.AsArray(referencesNode, referencesPointer, Rule, minItems: 1) is { } array)
        {
            for (var i = 0; i < array.Count; i++)
            {
                if (EvidenceReference.Read(array[i], ResourceReader.ItemPointer(referencesPointer, i), reader, kind == "agent_session", inMetadata) is { } reference)
                {
                    references.Add(reference);
                }
            }
        }

        MetadataEnvironment? environment = null;
        if (reader.TryGet(obj, "environment", pointer, Rule, required: false, out var environmentNode, out var environmentPointer))
        {
            environment = MetadataEnvironment.Read(environmentNode, environmentPointer, reader, provenanceEvent: false);
        }

        Audience? audience = null;
        if (reader.TryGet(obj, "allowed_audience", pointer, Rule, required: published, out var audienceNode, out var audiencePointer))
        {
            audience = Audience.Read(audienceNode, audiencePointer, reader);
            if (audience is not null && references.Exists(r => r.IsLocalFileUrl))
            {
                reader.Fail(Rules.EvidenceReferences, audiencePointer, "An entry that references a local file URL must omit 'allowed_audience'.");
            }
        }

        return reader.Errors.Count == before && summary is not null
            ? new EvidenceEntry(kind, at, by, references, summary, environment, result, audience)
            : null;
    }
}

/// <summary>A source supporting an evidence entry (<c>evidence.schema.json#/$defs/EvidenceReference</c>).</summary>
public sealed class EvidenceReference
{
    private EvidenceReference(string type, string value)
    {
        Type = type;
        Value = value;
    }

    /// <summary><c>url</c> or <c>file</c>.</summary>
    public string Type { get; }

    /// <summary>An absolute URL, or a bundle-relative file path.</summary>
    public string Value { get; }

    /// <summary><see langword="true"/> for a <c>url</c> reference to a local <c>file:</c> or <c>csp+file:</c> URL.</summary>
    public bool IsLocalFileUrl => Type == "url" && Lexical.IsFileUrl(Value);

    internal static EvidenceReference? Read(JsonNode? node, string pointer, ResourceReader reader, bool agentSession, bool inMetadata)
    {
        const string Rule = Rules.EvidenceReferences;
        if (reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        reader.RejectUnknown(obj, pointer, Rule, "type", "value");
        var type = reader.GetString(obj, "type", pointer, Rule, check: t => t is "url" or "file", expected: "url or file");
        var value = reader.GetString(obj, "value", pointer, Rule, check: v => v.Length > 0, expected: "a non-empty string");
        if (agentSession && type is not null and not "url")
        {
            reader.Fail(Rules.AgentSessionReferences, ResourceReader.Pointer(pointer, "type"), "Every reference in agent session evidence has type 'url'.");
        }

        if (type == "url" && value is not null && !Lexical.IsAbsoluteUrl(value))
        {
            reader.Fail(agentSession ? Rules.AgentSessionReferences : Rule, ResourceReader.Pointer(pointer, "value"), "Must be an absolute URL.");
        }
        else if (type == "file" && value is not null)
        {
            var valuePointer = ResourceReader.Pointer(pointer, "value");
            if (!Lexical.IsFilePath(value))
            {
                reader.Fail(Rules.Manifests, valuePointer, "Must be a valid bundle-relative file path.");
            }
            else if (inMetadata && !value.Contains('/', StringComparison.Ordinal))
            {
                reader.Fail(Rule, valuePointer, "Must name a file below a directory of the revision.");
            }
        }

        return reader.Errors.Count == before && type is not null && value is not null ? new EvidenceReference(type, value) : null;
    }
}

/// <summary>A summary of the scope of access or author-approved sharing (<c>audience.schema.json</c>, data-model 4.5).</summary>
public sealed class Audience
{
    private Audience(string scope) => Scope = scope;

    /// <summary><c>personal</c>, <c>shared</c>, <c>organization</c> or <c>public</c>. Scopes are not an ordered scale.</summary>
    public string Scope { get; }

    internal static Audience? Read(JsonNode? node, string pointer, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, Rules.Audience) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        reader.RejectUnknown(obj, pointer, Rules.Audience, "scope");
        var scope = reader.GetString(obj, "scope", pointer, Rules.Audience, check: s => s is "personal" or "shared" or "organization" or "public", expected: "personal, shared, organization or public");
        return reader.Errors.Count == before && scope is not null ? new Audience(scope) : null;
    }
}
