using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace CraftSharingProtocol.Model;

/// <summary>
/// A validated Craft manifest (<c>craft_manifest.json</c>, data-model 7.1): integrity records for the Craft document and assets.
/// </summary>
/// <remarks>
/// Asset paths are checked against the structural FilePath rules and must be inside a folder. NFC, byte limits,
/// case-fold collisions and file membership are revision checks.
/// </remarks>
public sealed class CraftManifest
{
    private const string Resource = "craft manifest";
    private const string Rule = Rules.Manifests;
    private const long MaxFileSize = 16_777_216;

    private readonly JsonObject _json;

    private CraftManifest(JsonObject json, string specVersion, string craftDocumentSha256, long craftDocumentSize, IReadOnlyDictionary<string, ManifestAsset> assets)
    {
        _json = json;
        SpecVersion = specVersion;
        CraftDocumentSha256 = craftDocumentSha256;
        CraftDocumentSize = craftDocumentSize;
        Assets = assets;
    }

    /// <summary>The <c>csp_spec</c> value.</summary>
    public string SpecVersion { get; }

    /// <summary>SHA-256 of the canonical Craft document bytes, as 64 lowercase hex digits.</summary>
    public string CraftDocumentSha256 { get; }

    /// <summary>Exact byte length of the canonical Craft document.</summary>
    public long CraftDocumentSize { get; }

    /// <summary>The supporting assets keyed by their paths relative to the revision root. Empty when there are none.</summary>
    public IReadOnlyDictionary<string, ManifestAsset> Assets { get; }

    /// <summary>Validates a Craft manifest.</summary>
    /// <param name="json">The parsed <c>craft_manifest.json</c> object.</param>
    /// <returns>The manifest.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule.</exception>
    public static CraftManifest Parse(JsonObject json) => ResourceParser.Parse(json, Resource, Read);

    /// <summary>Tries to validate a Craft manifest.</summary>
    /// <param name="json">The parsed <c>craft_manifest.json</c> object.</param>
    /// <param name="result">The manifest, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is a valid manifest.</returns>
    public static bool TryParse(JsonObject json, [NotNullWhen(true)] out CraftManifest? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, Read, out result, out errors);

    /// <summary>Returns a copy of the validated JSON object.</summary>
    /// <returns>A deep copy.</returns>
    public JsonObject ToJsonObject() => (JsonObject)_json.DeepClone();

    private static CraftManifest? Read(JsonObject json, ResourceReader reader)
    {
        reader.RejectUnknown(json, string.Empty, Rule, "csp_spec", "craft_document", "assets");
        var spec = reader.GetSpecVersion(json);

        string? sha256 = null;
        long? size = null;
        if (reader.TryGet(json, "craft_document", string.Empty, Rule, required: true, out var documentNode, out var documentPointer)
            && reader.AsObject(documentNode, documentPointer, Rule) is { } document)
        {
            reader.RejectUnknown(document, documentPointer, Rule, "sha256", "size");
            sha256 = reader.GetString(document, "sha256", documentPointer, Rule, check: Lexical.IsSha256Hex, expected: "64 lowercase hex digits");
            size = GetSize(document, documentPointer, reader);
        }

        var assets = new Dictionary<string, ManifestAsset>(StringComparer.Ordinal);
        if (reader.TryGet(json, "assets", string.Empty, Rule, required: false, out var assetsNode, out var assetsPointer)
            && reader.AsObject(assetsNode, assetsPointer, Rule) is { } assetsObject)
        {
            if (assetsObject.Count == 0)
            {
                reader.Fail(Rule, assetsPointer, "Omit assets when the revision has none.");
            }

            foreach (var (path, value) in assetsObject)
            {
                var assetPointer = ResourceReader.Pointer(assetsPointer, path);
                if (!Lexical.IsFilePath(path) || !path.Contains('/', StringComparison.Ordinal))
                {
                    reader.Fail(Rule, assetPointer, "An asset path must be a portable relative path inside a folder.");
                }

                if (ReadAsset(value, assetPointer, reader) is { } asset)
                {
                    assets.Add(path, asset);
                }
            }
        }

        return reader.IsValid && spec is not null && sha256 is not null && size is { } length
            ? new CraftManifest(json, spec, sha256, length, assets)
            : null;
    }

    private static long? GetSize(JsonObject obj, string pointer, ResourceReader reader) =>
        reader.TryGet(obj, "size", pointer, Rule, required: true, out var node, out var sizePointer)
            ? reader.AsInteger(node, sizePointer, Rule, 0, MaxFileSize)
            : null;

    private static ManifestAsset? ReadAsset(JsonNode? node, string pointer, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return null;
        }

        reader.RejectUnknown(obj, pointer, Rule, "sha256", "size", "media_type", "executable");
        var sha256 = reader.GetString(obj, "sha256", pointer, Rule, check: Lexical.IsSha256Hex, expected: "64 lowercase hex digits");
        var size = GetSize(obj, pointer, reader);
        var mediaType = reader.GetString(obj, "media_type", pointer, Rule, check: Lexical.IsMediaType, expected: "a type/subtype media type without parameters");
        bool? executable = reader.TryGet(obj, "executable", pointer, Rule, required: true, out var executableNode, out var executablePointer)
            ? reader.AsBoolean(executableNode, executablePointer, Rule)
            : null;

        return sha256 is not null && size is { } length && mediaType is not null && executable is { } isExecutable
            ? new ManifestAsset(sha256, length, mediaType, isExecutable)
            : null;
    }
}

/// <summary>
/// The integrity record of one asset in a Craft manifest (<c>integrity_manifest.schema.json#/$defs/FileEntry</c>).
/// </summary>
public sealed class ManifestAsset
{
    internal ManifestAsset(string sha256, long size, string mediaType, bool executable)
    {
        Sha256 = sha256;
        Size = size;
        MediaType = mediaType;
        Executable = executable;
    }

    /// <summary>SHA-256 of the exact file bytes, as 64 lowercase hex digits.</summary>
    public string Sha256 { get; }

    /// <summary>Exact byte length.</summary>
    public long Size { get; }

    /// <summary>The declared media type. A declaration, not proof of safety.</summary>
    public string MediaType { get; }

    /// <summary>The portable executable state.</summary>
    public bool Executable { get; }
}
