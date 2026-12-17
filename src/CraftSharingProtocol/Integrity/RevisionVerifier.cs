using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Integrity;

/// <summary>
/// Verifies Craft revisions under data-model 7.2 "Digest and verification", running the checks in order.
/// </summary>
/// <remarks>
/// Any failure rejects the whole revision with a <see cref="RevisionVerificationException"/> naming the failed step.
/// Nothing is repaired and no verified subset is returned.
/// </remarks>
public static class RevisionVerifier
{
    /// <summary>The manifest path, <c>craft_manifest.json</c>.</summary>
    public const string ManifestPath = "craft_manifest.json";

    /// <summary>The Craft document path, <c>CRAFT.md</c>.</summary>
    public const string DocumentPath = "CRAFT.md";

    /// <summary>The largest manifest, in bytes.</summary>
    public const int MaxManifestBytes = 65_536;

    /// <summary>The largest declared file, in bytes.</summary>
    public const long MaxFileBytes = 16_777_216;

    /// <summary>The largest combined declared size of all listed files, in bytes.</summary>
    public const long MaxTotalBytes = 33_554_432;

    private const string ManifestRule = "data-model.md#manifests-and-paths";
    private const string DigestRule = "data-model.md#digest-and-verification";
    private const string LayoutRule = "data-model.md#revision-layout";
    private const string EvidenceRule = "data-model.md#evidence-references";

    /// <summary>
    /// Runs steps 1 and 2 on exact manifest bytes: size limit, strict parse, shape, paths, total declared size and
    /// resource profile, then the manifest digest against <paramref name="expectedDigest"/>.
    /// </summary>
    /// <param name="manifestBytes">The exact manifest bytes as received.</param>
    /// <param name="expectedDigest">The digest selected from the CraftUri pin or the accepted Craft index.</param>
    /// <returns>The verified manifest.</returns>
    /// <exception cref="RevisionVerificationException">Step 1 or 2 failed.</exception>
    public static VerifiedManifest VerifyManifest(ReadOnlySpan<byte> manifestBytes, RevisionDigest expectedDigest)
    {
        if (manifestBytes.Length > MaxManifestBytes)
        {
            throw Fail(VerificationStep.Manifest, ManifestRule, string.Empty, $"The manifest exceeds {MaxManifestBytes} bytes.");
        }

        JsonObject json;
        try
        {
            json = StrictJson.ParseObject(manifestBytes, MaxManifestBytes);
        }
        catch (JsonException ex)
        {
            throw Fail(VerificationStep.Manifest, ManifestRule, string.Empty, "The manifest is not strict JSON: " + ex.Message);
        }

        var manifest = ValidateManifest(json);
        return CheckDigest(RevisionDigest.FromSha256(SHA256.HashData(manifestBytes)), expectedDigest, manifest);
    }

    /// <summary>
    /// Verifies a set of revision files, including <c>craft_manifest.json</c>, against an expected digest.
    /// </summary>
    /// <param name="files">The files as received. Paths must be unique.</param>
    /// <param name="expectedDigest">The digest selected from the CraftUri pin or the accepted Craft index.</param>
    /// <param name="requireComplete">
    /// <see langword="true"/> to require exactly the listed files and the manifest. <see langword="false"/> for a partial
    /// retrieval: the manifest and <c>CRAFT.md</c> are required, and any other included file must be a listed asset.
    /// </param>
    /// <param name="expectedCraftId">When set, the metadata must carry this Craft ID.</param>
    /// <returns>The verified revision.</returns>
    /// <exception cref="RevisionVerificationException">A check failed.</exception>
    public static VerifiedRevision Verify(IEnumerable<RevisionFile> files, RevisionDigest expectedDigest, bool requireComplete = true, CraftId? expectedCraftId = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        List<RevisionFile> list = [.. files];

        // Step 1: the manifest itself.
        var manifestFile = list.Find(f => f.Path == ManifestPath)
            ?? throw Fail(VerificationStep.Manifest, LayoutRule, string.Empty, $"The revision has no {ManifestPath}.");
        if (manifestFile.Executable)
        {
            throw Fail(VerificationStep.Manifest, ManifestRule, string.Empty, "The manifest must be non-executable.");
        }

        // Steps 1 and 2.
        var manifest = VerifyManifest(manifestFile.Content.Span, expectedDigest);

        // Step 3: the included paths.
        var errors = new List<ValidationError>();
        var included = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in list)
        {
            if (!included.Add(file.Path))
            {
                errors.Add(new ValidationError(DigestRule, string.Empty, $"'{file.Path}' is included more than once."));
            }
            else if (file.Path != ManifestPath && !manifest.IsListed(file.Path))
            {
                errors.Add(new ValidationError(ManifestRule, string.Empty, $"'{file.Path}' is not listed in the manifest."));
            }
        }

        if (!included.Contains(DocumentPath))
        {
            errors.Add(new ValidationError(LayoutRule, string.Empty, $"The revision has no {DocumentPath}."));
        }

        if (requireComplete)
        {
            foreach (var path in manifest.Manifest.Assets.Keys)
            {
                if (!included.Contains(path))
                {
                    errors.Add(new ValidationError(DigestRule, ResourceReader.Pointer("/assets", path), $"The listed asset '{path}' is missing, so the file set is not complete."));
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new RevisionVerificationException(VerificationStep.FileSet, errors);
        }

        // Step 4: every included listed file, before anything parses it.
        foreach (var file in list)
        {
            if (file.Path != ManifestPath)
            {
                manifest.VerifyFile(file.Path, file.Content.Span, file.Executable);
            }
        }

        // Step 5: metadata and content.
        var document = list.Find(f => f.Path == DocumentPath)!;
        var (metadata, body) = CraftContent.Validate(document.Content, expectedCraftId);
        CheckEvidenceFiles(metadata, manifest);
        var assets = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        foreach (var file in list)
        {
            if (file.Path is not (ManifestPath or DocumentPath))
            {
                assets.Add(file.Path, file.Content);
            }
        }

        return new VerifiedRevision(manifest, metadata, body, requireComplete, assets);
    }

    // Every file evidence reference must name a file listed in the manifest of the owning revision.
    private static void CheckEvidenceFiles(CraftMetadata metadata, VerifiedManifest manifest)
    {
        List<ValidationError> errors = [];
        for (var i = 0; i < metadata.Evidence.Count; i++)
        {
            var references = metadata.Evidence[i].References;
            for (var j = 0; j < references.Count; j++)
            {
                if (references[j] is { Type: "file" } reference && !manifest.IsListed(reference.Value))
                {
                    var pointer = ResourceReader.Pointer(ResourceReader.ItemPointer(ResourceReader.Pointer(ResourceReader.ItemPointer("/evidence", i), "references"), j), "value");
                    errors.Add(new ValidationError(EvidenceRule, pointer, $"The evidence file '{reference.Value}' is not listed in the manifest."));
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new RevisionVerificationException(VerificationStep.Content, errors);
        }
    }

    /// <summary>
    /// Verifies the revision projection of a <c>crafts/fetch</c> response (protocol 3.3.3, client verification
    /// steps 2 and 3): the RFC 8785 encoding of the manifest must match the selected digest, and <c>CRAFT.md</c>
    /// rebuilt from the metadata and exact content text must match the manifest.
    /// </summary>
    /// <remarks>
    /// Response shape, identity and index checks (step 1) and lifecycle state (step 4) belong to the caller.
    /// The result is never complete: assets remain unverified until fetched and checked with
    /// <see cref="VerifiedManifest.VerifyAsset"/>.
    /// </remarks>
    /// <param name="manifest"><c>craft.revision.manifest</c>.</param>
    /// <param name="metadata"><c>craft.revision.metadata</c>.</param>
    /// <param name="contentText"><c>craft.revision.content.text</c>, the exact Markdown body.</param>
    /// <param name="selectedDigest">The selected revision digest.</param>
    /// <param name="expectedCraftId">When set, the metadata must carry this Craft ID.</param>
    /// <returns>The verified revision.</returns>
    /// <exception cref="RevisionVerificationException">A check failed.</exception>
    public static VerifiedRevision VerifyFetchProjection(JsonObject manifest, JsonObject metadata, string contentText, RevisionDigest selectedDigest, CraftId? expectedCraftId = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(contentText);

        byte[] manifestBytes;
        try
        {
            manifestBytes = CanonicalJson.Serialize(manifest);
        }
        catch (ArgumentException ex)
        {
            throw Fail(VerificationStep.Manifest, ManifestRule, string.Empty, "The manifest cannot be encoded as RFC 8785 JSON: " + ex.Message);
        }

        var verified = VerifyManifest(manifestBytes, selectedDigest);

        byte[] document;
        try
        {
            document = CanonicalCraftDocument.Encode(metadata, contentText);
        }
        catch (ArgumentException ex)
        {
            throw Fail(VerificationStep.Content, "data-model.md#publication", string.Empty, "CRAFT.md cannot be rebuilt: " + ex.Message);
        }

        verified.VerifyFile(DocumentPath, document, executable: false);
        var (parsed, body) = CraftContent.Validate(document, expectedCraftId);
        return new VerifiedRevision(verified, parsed, body, isComplete: false, new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal));
    }

    private static CraftManifest ValidateManifest(JsonObject json)
    {
        if (!CraftManifest.TryParse(json, out var manifest, out var parseErrors))
        {
            throw new RevisionVerificationException(VerificationStep.Manifest, parseErrors);
        }

        var errors = new List<ValidationError>();
        var total = manifest.CraftDocumentSize;
        foreach (var (path, asset) in manifest.Assets)
        {
            total += asset.Size;
            if (ManifestPaths.CheckForm(path) is { } message)
            {
                errors.Add(new ValidationError(ManifestRule, ResourceReader.Pointer("/assets", path), message));
            }
        }

        if (total > MaxTotalBytes)
        {
            errors.Add(new ValidationError(ManifestRule, string.Empty, $"The listed files declare {total} bytes, more than {MaxTotalBytes}."));
        }

        if (errors.Count == 0)
        {
            ManifestPaths.CheckCollisions(
                [ManifestPath, DocumentPath, .. manifest.Assets.Keys],
                ManifestRule,
                path => path is ManifestPath or DocumentPath ? string.Empty : ResourceReader.Pointer("/assets", path),
                errors);
        }

        return errors.Count > 0 ? throw new RevisionVerificationException(VerificationStep.Manifest, errors) : manifest;
    }

    private static VerifiedManifest CheckDigest(RevisionDigest actual, RevisionDigest expected, CraftManifest manifest) =>
        string.Equals(actual.Value, expected.Value, StringComparison.Ordinal)
            ? new VerifiedManifest(actual, manifest)
            : throw Fail(VerificationStep.Digest, DigestRule, string.Empty, $"The manifest digest {actual} does not match the expected digest {expected}.");

    private static RevisionVerificationException Fail(VerificationStep step, string rule, string pointer, string message) =>
        new(step, [new ValidationError(rule, pointer, message)]);
}
