using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Tests.Yaml;

namespace CraftSharingProtocol.Tests.Integrity;

/// <summary>Builds revisions whose manifests and digests match the files, so each test breaks one thing.</summary>
internal sealed class RevisionBuilder
{
    public static readonly byte[] Document = FrontmatterSplitTests.NativeRevision("CRAFT.md");

    private readonly SortedDictionary<string, (byte[] Bytes, bool Executable, string MediaType)> _assets = new(StringComparer.Ordinal);

    public byte[] DocumentBytes { get; set; } = Document;

    public RevisionBuilder Asset(string path, string text, bool executable = false, string mediaType = "text/plain")
    {
        _assets[path] = (Encoding.UTF8.GetBytes(text), executable, mediaType);
        return this;
    }

    public JsonObject ManifestJson()
    {
        var manifest = new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["craft_document"] = new JsonObject { ["sha256"] = Hex(DocumentBytes), ["size"] = DocumentBytes.Length },
        };
        if (_assets.Count > 0)
        {
            var assets = new JsonObject();
            foreach (var (path, (bytes, executable, mediaType)) in _assets)
            {
                assets[path] = new JsonObject { ["sha256"] = Hex(bytes), ["size"] = bytes.Length, ["media_type"] = mediaType, ["executable"] = executable };
            }

            manifest["assets"] = assets;
        }

        return manifest;
    }

    public byte[] ManifestBytes() => CanonicalJson.Serialize(ManifestJson());

    public RevisionDigest Digest() => Digest(ManifestBytes());

    public List<RevisionFile> Files()
    {
        List<RevisionFile> files =
        [
            new(RevisionVerifier.ManifestPath, ManifestBytes(), false),
            new(RevisionVerifier.DocumentPath, DocumentBytes, false),
        ];
        files.AddRange(_assets.Select(a => new RevisionFile(a.Key, a.Value.Bytes, a.Value.Executable)));
        return files;
    }

    public static RevisionDigest Digest(ReadOnlySpan<byte> bytes) => RevisionDigest.Parse("sha256:" + Hex(bytes));

    public static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static List<RevisionFile> Replace(List<RevisionFile> files, string path, Func<RevisionFile, RevisionFile> change) =>
        [.. files.Select(f => f.Path == path ? change(f) : f)];
}
