using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Tests.Yaml;

namespace CraftSharingProtocol.Tests.Integrity;

public sealed class RevisionVerifierTests
{
    private static readonly RevisionDigest Zero = RevisionDigest.Parse("sha256:" + new string('0', 64));

    [Fact]
    public void Verify_CompleteRevision_ReturnsMetadataBodyAndAssets()
    {
        var builder = new RevisionBuilder().Asset("scripts/run.sh", "echo hi\n", executable: true).Asset("references/a.txt", "a");

        var revision = RevisionVerifier.Verify(builder.Files(), builder.Digest());

        Assert.True(revision.IsComplete);
        Assert.Equal(builder.Digest(), revision.Manifest.Digest);
        Assert.Equal("retry-helper", revision.Metadata.Name);
        Assert.Equal("Retry carefully.\n", revision.Body);
        Assert.Equal(["references/a.txt", "scripts/run.sh"], revision.Assets.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Verify_PartialRetrieval_IsNotComplete()
    {
        var builder = new RevisionBuilder().Asset("references/a.txt", "a");
        var files = builder.Files().Where(f => f.Path != "references/a.txt");

        var revision = RevisionVerifier.Verify(files, builder.Digest(), requireComplete: false);

        Assert.False(revision.IsComplete);
        Assert.Empty(revision.Assets);
        Assert.Equal(VerificationStep.FileSet, Fails(builder.Files().Where(f => f.Path != "references/a.txt"), builder.Digest()).Step);
    }

    // Check order (data-model 7.2): when several checks would fail, the earliest one is reported.
    [Fact]
    public void CheckOrder_BadPathAndWrongDigest_FailsOnManifest()
    {
        var builder = new RevisionBuilder().Asset("references/é", "x");

        var ex = Fails(builder.Files(), Zero);

        Assert.Equal(VerificationStep.Manifest, ex.Step);
        Assert.Contains("Normalization Form C", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckOrder_WrongDigestAndUnlistedFile_FailsOnDigest()
    {
        var builder = new RevisionBuilder();
        var files = builder.Files();
        files.Add(new RevisionFile("references/extra.txt", new byte[1], false));

        Assert.Equal(VerificationStep.Digest, Fails(files, Zero).Step);
    }

    [Fact]
    public void CheckOrder_UnlistedFileAndBadHash_FailsOnFileSet()
    {
        var builder = new RevisionBuilder();
        var files = RevisionBuilder.Replace(builder.Files(), "CRAFT.md", f => f with { Content = new byte[f.Content.Length] });
        files.Add(new RevisionFile("references/extra.txt", new byte[1], false));

        Assert.Equal(VerificationStep.FileSet, Fails(files, builder.Digest()).Step);
    }

    [Fact]
    public void CheckOrder_BadHashAndBadMetadata_FailsOnFileIntegrity()
    {
        var builder = new RevisionBuilder();
        var files = RevisionBuilder.Replace(builder.Files(), "CRAFT.md", f => f with { Content = Encoding.UTF8.GetBytes("no frontmatter") });

        Assert.Equal(VerificationStep.FileIntegrity, Fails(files, builder.Digest()).Step);
    }

    [Fact]
    public void CheckOrder_VerifiedButInvalidMetadata_FailsOnContent()
    {
        var builder = new RevisionBuilder { DocumentBytes = Encoding.UTF8.GetBytes("---\nname: x\n---\nBody\n") };

        Assert.Equal(VerificationStep.Content, Fails(builder.Files(), builder.Digest()).Step);
    }

    [Fact]
    public void Verify_DigestIsHashOfExactBytes()
    {
        var builder = new RevisionBuilder();
        var spaced = Encoding.UTF8.GetBytes(" " + Encoding.UTF8.GetString(builder.ManifestBytes()));
        var files = RevisionBuilder.Replace(builder.Files(), "craft_manifest.json", f => f with { Content = spaced });

        Assert.Equal(VerificationStep.Digest, Fails(files, builder.Digest()).Step);
        Assert.True(RevisionVerifier.Verify(files, RevisionBuilder.Digest(spaced)).IsComplete);
    }

    [Fact]
    public void Verify_EvidenceFileListedInManifest_Passes()
    {
        var builder = new RevisionBuilder { DocumentBytes = FrontmatterSplitTests.NativeRevision("supporting-evidence.md") }
            .Asset("skills/helper.skill", "helper");

        var revision = RevisionVerifier.Verify(builder.Files(), builder.Digest());

        Assert.Equal(["skills/helper.skill"], revision.Metadata.EvidenceFilePaths);
    }

    [Fact]
    public void Verify_EvidenceFileNotListedInManifest_FailsOnContent()
    {
        var builder = new RevisionBuilder { DocumentBytes = FrontmatterSplitTests.NativeRevision("supporting-evidence.md") };

        var ex = Fails(builder.Files(), builder.Digest());

        Assert.Equal(VerificationStep.Content, ex.Step);
        var error = Assert.Single(ex.Errors);
        Assert.Equal("data-model.md#evidence-references", error.Rule);
        Assert.Equal("/evidence/0/references/0/value", error.JsonPointer);
    }

    [Fact]
    public void Verify_MissingManifest_FailsOnManifest()
    {
        var builder = new RevisionBuilder();

        Assert.Equal(VerificationStep.Manifest, Fails(builder.Files().Skip(1), builder.Digest()).Step);
    }

    [Fact]
    public void Verify_ExecutableManifest_FailsOnManifest()
    {
        var builder = new RevisionBuilder();
        var files = RevisionBuilder.Replace(builder.Files(), "craft_manifest.json", f => f with { Executable = true });

        Assert.Equal(VerificationStep.Manifest, Fails(files, builder.Digest()).Step);
    }

    [Fact]
    public void Verify_OversizedManifest_FailsOnManifest()
    {
        var bytes = new byte[RevisionVerifier.MaxManifestBytes + 1];
        Array.Fill(bytes, (byte)' ');
        var builder = new RevisionBuilder();
        var files = RevisionBuilder.Replace(builder.Files(), "craft_manifest.json", f => f with { Content = bytes });

        Assert.Equal(VerificationStep.Manifest, Fails(files, RevisionBuilder.Digest(bytes)).Step);
    }

    [Fact]
    public void VerifyManifest_TotalDeclaredSizeOver32MiB_Fails()
    {
        var manifest = new RevisionBuilder().ManifestJson();
        var assets = new JsonObject();
        for (var i = 0; i < 2; i++)
        {
            assets[$"blobs/{i}"] = new JsonObject { ["sha256"] = new string('a', 64), ["size"] = RevisionVerifier.MaxFileBytes, ["media_type"] = "application/octet-stream", ["executable"] = false };
        }

        manifest["assets"] = assets;
        var bytes = CanonicalJson.Serialize(manifest);

        var ex = Assert.Throws<RevisionVerificationException>(() => RevisionVerifier.VerifyManifest(bytes, RevisionBuilder.Digest(bytes)));
        Assert.Equal(VerificationStep.Manifest, ex.Step);
    }

    [Fact]
    public void Verify_ExecutableDocument_FailsOnFileIntegrity()
    {
        var builder = new RevisionBuilder();
        var files = RevisionBuilder.Replace(builder.Files(), "CRAFT.md", f => f with { Executable = true });

        Assert.Equal(VerificationStep.FileIntegrity, Fails(files, builder.Digest()).Step);
    }

    [Fact]
    public void Verify_AssetModeMismatch_FailsOnFileIntegrity()
    {
        var builder = new RevisionBuilder().Asset("scripts/run.sh", "x", executable: true);
        var files = RevisionBuilder.Replace(builder.Files(), "scripts/run.sh", f => f with { Executable = false });

        Assert.Equal(VerificationStep.FileIntegrity, Fails(files, builder.Digest()).Step);
    }

    [Fact]
    public void Verify_DuplicateIncludedPath_FailsOnFileSet()
    {
        var builder = new RevisionBuilder();
        var files = builder.Files();
        files.Add(files[1]);

        Assert.Equal(VerificationStep.FileSet, Fails(files, builder.Digest()).Step);
    }

    [Fact]
    public void Verify_MissingDocumentInPartialSet_FailsOnFileSet()
    {
        var builder = new RevisionBuilder();
        var ex = Assert.Throws<RevisionVerificationException>(() =>
            RevisionVerifier.Verify(builder.Files().Take(1), builder.Digest(), requireComplete: false));

        Assert.Equal(VerificationStep.FileSet, ex.Step);
    }

    [Fact]
    public void Verify_ExpectedCraftId_IsChecked()
    {
        var builder = new RevisionBuilder();
        var other = CraftId.Parse("craft_48m7ma64yc8zsag09zsd2xr2gf");

        Assert.Equal(VerificationStep.Content, Assert.Throws<RevisionVerificationException>(() =>
            RevisionVerifier.Verify(builder.Files(), builder.Digest(), expectedCraftId: other)).Step);
        Assert.NotNull(RevisionVerifier.Verify(builder.Files(), builder.Digest(), expectedCraftId: CraftId.Parse("craft_4z3gq4mysx9j79mr9dby5grfgq")));
    }

    [Theory]
    [InlineData("Use {{csp_pref.api_url}}.\n", false)]
    [InlineData("Use {{csp_pref.Api}} and {{other.key}}.\n", true)]
    [InlineData("Use {{ csp_pref.api_url }}.\n", true)]
    public void Verify_PreferenceTokens_MustBeDeclared(string body, bool valid)
    {
        var text = Encoding.UTF8.GetString(RevisionBuilder.Document).Replace("Retry carefully.\n", body, StringComparison.Ordinal);
        var builder = new RevisionBuilder { DocumentBytes = Encoding.UTF8.GetBytes(text) };

        if (valid)
        {
            Assert.Equal(body, RevisionVerifier.Verify(builder.Files(), builder.Digest()).Body);
        }
        else
        {
            Assert.Equal("data-model.md#preferences", Fails(builder.Files(), builder.Digest()).Errors[0].Rule);
        }
    }

    private static RevisionVerificationException Fails(IEnumerable<RevisionFile> files, RevisionDigest digest) =>
        Assert.Throws<RevisionVerificationException>(() => RevisionVerifier.Verify(files, digest));
}
