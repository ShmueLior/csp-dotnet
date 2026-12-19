using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Model;

/// <summary>
/// Validated store metadata (<c>csp_store.json</c>, data-model 5.1).
/// </summary>
public sealed class StoreMetadata
{
    private const string Resource = "store metadata";
    private const string Rule = Rules.StoreMetadata;

    private readonly JsonObject _json;

    private StoreMetadata(JsonObject json, string specVersion, StoreUri uri, string name, string description, string guidelines, IReadOnlyList<string> tags, StoreCurator curator, RevisionDigest digest)
    {
        _json = json;
        SpecVersion = specVersion;
        Uri = uri;
        Name = name;
        Description = description;
        Guidelines = guidelines;
        Tags = tags;
        Curator = curator;
        Digest = digest;
    }

    /// <summary>The <c>csp_spec</c> value.</summary>
    public string SpecVersion { get; }

    /// <summary>The canonical StoreUri. Consumers must check it matches the store's location before relying on it.</summary>
    public StoreUri Uri { get; }

    /// <summary>The store name.</summary>
    public string Name { get; }

    /// <summary>One-line description of the store's audience and scope.</summary>
    public string Description { get; }

    /// <summary>Advisory publishing policy. Never parse it for structured data.</summary>
    public string Guidelines { get; }

    /// <summary>Topics that describe the store, in order.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>The person or organization responsible for the store.</summary>
    public StoreCurator Curator { get; }

    /// <summary>
    /// The store metadata digest: SHA-256 of the RFC 8785 canonical JSON of the metadata without <c>csp_spec</c>.
    /// </summary>
    public RevisionDigest Digest { get; }

    /// <summary>Validates store metadata.</summary>
    /// <param name="json">The parsed <c>csp_store.json</c> object.</param>
    /// <returns>The store metadata.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule.</exception>
    public static StoreMetadata Parse(JsonObject json) => ResourceParser.Parse(json, Resource, Read);

    /// <summary>Tries to validate store metadata.</summary>
    /// <param name="json">The parsed <c>csp_store.json</c> object.</param>
    /// <param name="result">The store metadata, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is valid store metadata.</returns>
    public static bool TryParse(JsonObject json, [NotNullWhen(true)] out StoreMetadata? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, Read, out result, out errors);

    /// <summary>Returns a copy of the validated JSON object.</summary>
    /// <returns>A deep copy.</returns>
    public JsonObject ToJsonObject() => (JsonObject)_json.DeepClone();

    /// <summary>
    /// <see langword="true"/> when <paramref name="value"/> is a StoreUri in its canonical spelling with a lowercase scheme,
    /// as persisted store metadata requires.
    /// </summary>
    internal static bool IsCanonicalUri(string value) =>
        StoreUri.TryParse(value, out var uri) && uri.Value == value && !uri.Scheme.Any(char.IsAsciiLetterUpper);

    /// <summary>
    /// The expected spelling of the <c>uri</c> member. A <c>csp+file</c> URI with a Windows drive colon, such as
    /// <c>csp+file:///C:/stores/a</c>, gets a hint with its canonical <c>%3A</c> spelling.
    /// </summary>
    private static string CanonicalUriExpectation(JsonNode? node)
    {
        const string Expected = "a StoreUri in canonical spelling";
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text)
            || !StoreUri.TryParse(text, out var uri) || uri.Scheme != "csp+file" || uri.Value == text)
        {
            return Expected;
        }

        // csp+file:///X%3A or csp+file:///X%3A/...: a single drive letter, written with a plain colon in the input.
        const string Prefix = "csp+file:///";
        var path = uri.Value.AsSpan(Prefix.Length);
        var isDrive = uri.Value.StartsWith(Prefix, StringComparison.Ordinal) && path.Length >= 4
            && char.IsAsciiLetter(path[0]) && path[1..4].SequenceEqual("%3A") && (path.Length == 4 || path[4] == '/')
            && text.Contains(path[0] + ":", StringComparison.Ordinal);
        return isDrive
            ? $"{Expected}. A Windows drive colon is written as %3A: use '{uri.Value}'"
            : Expected;
    }

    private static StoreMetadata? Read(JsonObject json, ResourceReader reader)
    {
        reader.RejectUnknown(json, string.Empty, Rule, "csp_spec", "uri", "name", "description", "guidelines", "tags", "curator");
        var spec = reader.GetSpecVersion(json);
        var uriText = reader.GetString(json, "uri", string.Empty, Rules.StoreUri, check: IsCanonicalUri, expected: CanonicalUriExpectation(json["uri"]));
        var name = reader.GetString(json, "name", string.Empty, Rule, check: Lexical.IsCraftName, expected: "a lowercase name such as alice-dev");
        var description = reader.GetString(json, "description", string.Empty, Rule);
        var guidelines = reader.GetString(json, "guidelines", string.Empty, Rule);
        var tags = reader.GetTags(json, "tags", string.Empty, required: true);
        StoreCurator? curator = null;
        if (reader.TryGet(json, "curator", string.Empty, Rule, required: true, out var curatorNode, out var curatorPointer))
        {
            curator = StoreCurator.Read(curatorNode, curatorPointer, Rule, reader);
        }

        if (!reader.IsValid || spec is null || uriText is null || name is null || description is null || guidelines is null || tags is null || curator is null)
        {
            return null;
        }

        var digestInput = (JsonObject)json.DeepClone();
        digestInput.Remove("csp_spec");
        RevisionDigest digest;
        try
        {
            digest = CanonicalJson.Sha256Digest(digestInput);
        }
        catch (ArgumentException ex)
        {
            reader.Fail(Rule, string.Empty, "The metadata cannot be canonicalized: " + ex.Message);
            return null;
        }

        return new StoreMetadata(json, spec, StoreUri.Parse(uriText), name, description, guidelines, tags, curator, digest);
    }
}

/// <summary>
/// The curator of a store (<c>store_metadata.schema.json#/$defs/Curator</c>).
/// </summary>
public sealed class StoreCurator
{
    private StoreCurator(string uri, string? name, string? email, string? url)
    {
        Uri = uri;
        Name = name;
        Email = email;
        Url = url;
    }

    /// <summary>The curator's UserUri. Use it as the curator's identity, never the optional fields.</summary>
    public string Uri { get; }

    /// <summary>Display name, if given.</summary>
    public string? Name { get; }

    /// <summary>Contact address, if given.</summary>
    public string? Email { get; }

    /// <summary>Public <c>https://</c> homepage or profile, if given.</summary>
    public string? Url { get; }

    internal static StoreCurator? Read(JsonNode? node, string pointer, string rule, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, rule) is not { } obj)
        {
            return null;
        }

        reader.RejectUnknown(obj, pointer, rule, "uri", "name", "email", "url");
        var uri = reader.GetUserUri(obj, "uri", pointer, rule);
        var name = reader.GetString(obj, "name", pointer, rule, required: false);
        var email = reader.GetString(obj, "email", pointer, rule, required: false);
        var url = reader.GetString(obj, "url", pointer, rule, required: false, check: Lexical.IsCuratorUrl, expected: "an absolute https:// URL");
        return uri is not null ? new StoreCurator(uri, name, email, url) : null;
    }
}
