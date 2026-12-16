using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Tests.Integrity;

public sealed class FetchProjectionTests
{
    // result.craft.revision from the MINIMAL.md "verified retrieval example" (spec 0.19.0), except the digest.
    // MINIMAL.md shows sha256:2968a53c..., which is not the SHA-256 of the RFC 8785 encoding of the manifest it
    // shows. The digest below is. The manifest, metadata and content text are byte for byte the published ones,
    // and the rebuilt CRAFT.md matches the published craft_document record (385 bytes, sha256 98a18572...).
    private const string Revision = """
        {
          "digest": "sha256:9526c8d70da8a8bb01b41f8f6e09bee063531e67acb42c95402ed2647c35d346",
          "manifest": {
            "csp_spec": "0.19.0",
            "craft_document": {
              "sha256": "98a18572f57ef7a850d33c9a9b5b51fdab1dea47c2eb2d32a9af051f6c966b30",
              "size": 385
            }
          },
          "metadata": {
            "csp_spec": "0.19.0",
            "id": "craft_4z3gq4mysx9j79mr9dby5grfgq",
            "name": "retry-helper",
            "description": "Bound retries",
            "kinds": ["procedure"],
            "applicability_contexts": ["Transient failures"],
            "provenance": [{
              "action": "created",
              "at": "2026-09-21T13:07:00.000Z",
              "by": "github.com/alice",
              "environment": {
                "csp.client.name": "sdk",
                "csp.client.version": "0.1.0"
              }
            }]
          },
          "content": {"text": "Retry carefully.\n"}
        }
        """;

    private static readonly RevisionDigest PublishedDigest = RevisionDigest.Parse("sha256:2968a53ca4e4204ade33c197f21dea72e49a75603efd996a3997bd1e63c91e5c");

    private static readonly CraftId Id = CraftId.Parse("craft_4z3gq4mysx9j79mr9dby5grfgq");

    [Fact]
    public void MinimalExample_Verifies()
    {
        var (manifest, metadata, text, digest) = Load();

        var revision = RevisionVerifier.VerifyFetchProjection(manifest, metadata, text, digest, Id);

        Assert.Equal(digest, revision.Manifest.Digest);
        Assert.Equal("retry-helper", revision.Metadata.Name);
        Assert.Equal("Retry carefully.\n", revision.Body);
        Assert.False(revision.IsComplete);
    }

    [Fact]
    public void MinimalExample_PublishedDigest_FailsOnDigest()
    {
        var (manifest, metadata, text, _) = Load();

        Assert.Equal(VerificationStep.Digest, Fails(manifest, metadata, text, PublishedDigest).Step);
    }

    [Fact]
    public void ChangedText_FailsOnFileIntegrity()
    {
        var (manifest, metadata, _, digest) = Load();

        Assert.Equal(VerificationStep.FileIntegrity, Fails(manifest, metadata, "Retry carefully!\n", digest).Step);
        Assert.Equal(VerificationStep.FileIntegrity, Fails(manifest, metadata, "Retry carefully.\r\n", digest).Step);
    }

    [Fact]
    public void ChangedMetadata_FailsOnFileIntegrity()
    {
        var (manifest, metadata, text, digest) = Load();
        metadata["description"] = "Bound retries!";

        Assert.Equal(VerificationStep.FileIntegrity, Fails(manifest, metadata, text, digest).Step);
    }

    [Fact]
    public void ChangedManifest_FailsOnDigest()
    {
        var (manifest, metadata, text, digest) = Load();
        manifest["craft_document"]!["size"] = 386;

        Assert.Equal(VerificationStep.Digest, Fails(manifest, metadata, text, digest).Step);
    }

    [Fact]
    public void ManifestMemberOrder_DoesNotMatter()
    {
        var (_, metadata, text, digest) = Load();
        var reordered = new JsonObject
        {
            ["craft_document"] = new JsonObject { ["size"] = 385, ["sha256"] = "98a18572f57ef7a850d33c9a9b5b51fdab1dea47c2eb2d32a9af051f6c966b30" },
            ["csp_spec"] = "0.19.0",
        };

        Assert.NotNull(RevisionVerifier.VerifyFetchProjection(reordered, metadata, text, digest));
    }

    [Fact]
    public void WrongCraftId_FailsOnContent()
    {
        var (manifest, metadata, text, digest) = Load();

        var ex = Assert.Throws<RevisionVerificationException>(() => RevisionVerifier.VerifyFetchProjection(
            manifest, metadata, text, digest, CraftId.Parse("craft_48m7ma64yc8zsag09zsd2xr2gf")));
        Assert.Equal(VerificationStep.Content, ex.Step);
    }

    private static RevisionVerificationException Fails(JsonObject manifest, JsonObject metadata, string text, RevisionDigest digest) =>
        Assert.Throws<RevisionVerificationException>(() => RevisionVerifier.VerifyFetchProjection(manifest, metadata, text, digest));

    private static (JsonObject Manifest, JsonObject Metadata, string Text, RevisionDigest Digest) Load()
    {
        var revision = StrictJson.ParseObject(Encoding.UTF8.GetBytes(Revision), int.MaxValue);
        return (
            revision["manifest"]!.AsObject(),
            revision["metadata"]!.AsObject(),
            (string)revision["content"]!["text"]!,
            RevisionDigest.Parse((string)revision["digest"]!));
    }
}
