using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests.Model;

public sealed class ModelTests
{
    private const string Id = "craft_4z3gq4mysx9j79mr9dby5grfgq";
    private const string DigestA = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string DigestB = "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private const string Store = """
        {
          "csp_spec": "0.19.0",
          "uri": "csp+https://example.com/alice/craft-store",
          "name": "alice-dev",
          "description": "Crafts for building resilient API clients.",
          "guidelines": "We publish API client techniques with clear instructions and validation evidence.",
          "tags": ["resilience"],
          "curator": { "uri": "example.com/alice" }
        }
        """;

    private const string Index = $$"""
        {
          "csp_spec": "0.19.0",
          "id": "{{Id}}",
          "default_revision_digest": "{{DigestB}}",
          "updated_at": "2026-10-02T08:00:00.000Z",
          "deprecated": {
            "at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": "Superseded.",
            "replaced_by": ["csp+file:///srv/crafts#craft_48m7ma64yc8zsag09zsd2xr2gf"]
          },
          "revisions": {
            "{{DigestA}}": {
              "published_at": "2026-09-01T08:00:00.000Z", "by": "example.com/alice",
              "deleted": { "at": "2026-09-15T08:00:00.000Z", "by": "example.com/alice" }
            },
            "{{DigestB}}": {
              "published_at": "2026-10-01T08:00:00.000Z", "by": "example.com/bob",
              "source": "csp+https://example.com/other#{{Id}}@{{DigestA}}",
              "revoked": { "at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": "Broken." }
            }
          }
        }
        """;

    private const string Manifest = """
        {
          "csp_spec": "0.19.0",
          "craft_document": { "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "size": 120 },
          "assets": {
            "scripts/run.sh": { "sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "size": 0, "media_type": "text/x-shellscript", "executable": true }
          }
        }
        """;

    private const string Tombstone = $$"""
        {
          "csp_spec": "0.19.0",
          "id": "{{Id}}",
          "updated_at": "2026-10-02T08:00:00.000Z",
          "deleted": { "at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": "Wrong store." }
        }
        """;

    private const string Metadata = $$"""
        {
          "csp_spec": "0.19.0",
          "id": "{{Id}}",
          "kinds": ["procedure", "acme.com/rubric"],
          "name": "api-clients__retry-with-backoff",
          "description": "Exponential backoff with jitter for transient API failures.",
          "applicability_contexts": ["An API client receives HTTP 429."],
          "tags": ["http"],
          "x-unknown": { "kept": true },
          "provenance": [
            { "action": "created", "at": "2026-01-15T14:32:18.000Z", "by": "example.com/alice",
              "environment": { "csp.client.name": "cli", "csp.client.version": "0.14.0", "os.type": "linux", "custom.flag": true } },
            { "action": "revised", "at": "2026-02-15T14:32:18.000Z", "by": "example.com/alice", "parent": "{{DigestA}}",
              "environment": { "csp.client.name": "cli", "csp.client.version": "", "custom.list": ["a", "b"] } }
          ]
        }
        """;

    [Fact]
    public void StoreMetadata_ParsesAndComputesTheDigestWithoutCspSpec()
    {
        var metadata = StoreMetadata.Parse(Parse(Store));

        Assert.Equal("0.19.0", metadata.SpecVersion);
        Assert.Equal("csp+https://example.com/alice/craft-store", metadata.Uri.Value);
        Assert.Equal("alice-dev", metadata.Name);
        Assert.Equal(["resilience"], metadata.Tags);
        Assert.Equal("example.com/alice", metadata.Curator.Uri);
        Assert.Null(metadata.Curator.Url);

        // SHA-256 of the RFC 8785 form of the object above without csp_spec.
        Assert.Equal("sha256:5fe82ceac469ab7ab28f3529ba9e11047a09dea16b49b9b970d15c92e8a5c34d", metadata.Digest.Value);
    }

    [Fact]
    public void StoreMetadata_DigestIgnoresCspSpecAndMemberOrder()
    {
        var original = Parse(Store);
        var reordered = new JsonObject();
        foreach (var name in original.Select(member => member.Key).Reverse())
        {
            reordered[name] = original[name]!.DeepClone();
        }

        reordered["csp_spec"] = "0.19.7";

        Assert.Equal(StoreMetadata.Parse(Parse(Store)).Digest, StoreMetadata.Parse(reordered).Digest);
    }

    [Theory]
    [InlineData("csp+file:/srv/crafts")]
    [InlineData("csp+file://localhost/srv/crafts")]
    [InlineData("CSP+HTTPS://example.com/store")]
    [InlineData("csp+https://Example.com/store")]
    [InlineData("csp+https://example.com:443/store")]
    [InlineData("csp+https://example.com/%7e")]
    [InlineData("CSP+DEMO://a/b")]
    [InlineData("https://example.com/store")]
    public void StoreMetadata_RequiresTheCanonicalUri(string uri)
    {
        var json = Parse(Store);
        json["uri"] = uri;

        var errors = Invalid(StoreMetadata.TryParse(json, out var metadata, out var e), metadata, e);

        Assert.Equal(new ValidationError("data-model.md#store-uri", "/uri", "Must be a StoreUri in canonical spelling."), Assert.Single(errors));
    }

    [Theory]
    [InlineData("csp+file:///C:/stores/a", "csp+file:///C%3A/stores/a")]
    [InlineData("csp+file:///c:", "csp+file:///c%3A")]
    [InlineData("csp+file://localhost/D:/x", "csp+file:///D%3A/x")]
    public void StoreMetadata_DriveColon_HintsPercentEncodedSpelling(string uri, string canonical)
    {
        var json = Parse(Store);
        json["uri"] = uri;

        var errors = Invalid(StoreMetadata.TryParse(json, out var metadata, out var e), metadata, e);

        var error = Assert.Single(errors);
        Assert.Equal("/uri", error.JsonPointer);
        Assert.StartsWith("Must be a StoreUri in canonical spelling.", error.Message, StringComparison.Ordinal);
        Assert.Contains($"'{canonical}'", error.Message, StringComparison.Ordinal);
        Assert.Contains("%3A", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("csp+file:///srv/a:b")]
    [InlineData("csp+file:///CD:/x")]
    public void StoreMetadata_OtherColons_HaveNoDriveHint(string uri)
    {
        var json = Parse(Store);
        json["uri"] = uri;

        var errors = Invalid(StoreMetadata.TryParse(json, out var metadata, out var e), metadata, e);

        Assert.Equal("Must be a StoreUri in canonical spelling.", Assert.Single(errors).Message);
    }

    [Fact]
    public void StoreMetadata_ReportsEveryViolationWithRuleAndPointer()
    {
        var json = Parse(Store);
        json.Remove("guidelines");
        json["tags"] = new JsonArray(" padded", "ok", "ok");
        json["curator"] = new JsonObject { ["uri"] = "alice", ["url"] = "http://example.com", ["extra"] = 1 };
        json["unknown"] = 1;

        var errors = Invalid(StoreMetadata.TryParse(json, out var metadata, out var e), metadata, e);

        Assert.Equivalent(
            new[]
            {
                ("data-model.md#store-metadata", "/unknown"),
                ("data-model.md#store-metadata", "/guidelines"),
                ("data-model.md#tags", "/tags/0"),
                ("data-model.md#store-metadata", "/curator/extra"),
                ("data-model.md#user-uri", "/curator/uri"),
                ("data-model.md#store-metadata", "/curator/url"),
            },
            errors.Select(error => (error.Rule, error.JsonPointer)));
        var exception = Assert.Throws<ResourceValidationException>(() => StoreMetadata.Parse(json));
        Assert.Equal(errors, exception.Errors);
        Assert.Contains("/curator/uri", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.20.0")]
    [InlineData("0.18.3")]
    [InlineData("1.19.0")]
    [InlineData("0.19")]
    [InlineData("0.19.")]
    [InlineData("0.19.01")]
    [InlineData("0.19.0-rc.1")]
    [InlineData("")]
    public void SpecGate_RefusesOtherVersions(string version)
    {
        foreach (var resource in new[] { Store, Index, Manifest, Tombstone, Metadata })
        {
            var json = Parse(resource);
            json["csp_spec"] = version;

            var errors = Invalid(TryParseAny(json, resource), null, Errors(json, resource));

            var error = Assert.Single(errors);
            Assert.Equal("data-model.md#conformance", error.Rule);
            Assert.Equal("/csp_spec", error.JsonPointer);
        }
    }

    [Theory]
    [InlineData("0.19.0")]
    [InlineData("0.19.1")]
    [InlineData("0.19.12")]
    public void SpecGate_AcceptsThePatchLine(string version)
    {
        foreach (var resource in new[] { Store, Index, Manifest, Tombstone, Metadata })
        {
            var json = Parse(resource);
            json["csp_spec"] = version;

            Assert.True(TryParseAny(json, resource), version);
        }
    }

    [Fact]
    public void CraftIndex_ParsesPublicationsAndLifecycle()
    {
        var index = CraftIndex.Parse(Parse(Index));

        Assert.Equal(Id, index.Id.Value);
        Assert.Equal(DigestB, index.DefaultRevisionDigest.Value);
        Assert.Equal(new DateTimeOffset(2026, 10, 2, 8, 0, 0, TimeSpan.Zero), index.UpdatedAt.Instant);
        Assert.Equal("Superseded.", index.Deprecated!.Reason);
        Assert.Equal("csp+file:///srv/crafts#craft_48m7ma64yc8zsag09zsd2xr2gf", Assert.Single(index.Deprecated.ReplacedBy).Value);
        Assert.Equal(2, index.Revisions.Count);
        var deleted = index.Revisions[RevisionDigest.Parse(DigestA)];
        Assert.NotNull(deleted.Deleted);
        Assert.Null(deleted.Revoked);
        Assert.Null(deleted.Source);
        var current = index.Revisions[RevisionDigest.Parse(DigestB)];
        Assert.Equal("example.com/bob", current.By);
        Assert.True(current.Source!.Value.IsPinned);
        Assert.Equal("Broken.", current.Revoked!.Reason);
        Assert.Empty(current.Revoked.ReplacedBy);
    }

    [Theory]
    [InlineData("""{"default_revision_digest": "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc"}""", "data-model.md#craft-index", "/default_revision_digest")]
    [InlineData("""{"default_revision_digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""", "data-model.md#revision-deletion", "/default_revision_digest")]
    [InlineData("""{"default_revision_digest": "sha256:BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB"}""", "data-model.md#craft-index", "/default_revision_digest")]
    [InlineData("""{"id": "craft_00000000000008000000000000"}""", "data-model.md#lexical-rules", "/id")]
    [InlineData("""{"updated_at": "2026-02-30T08:00:00.000Z"}""", "data-model.md#lexical-rules", "/updated_at")]
    [InlineData("""{"name": "retry"}""", "data-model.md#craft-index", "/name")]
    [InlineData("""{"revisions": {}}""", "data-model.md#craft-index", "/revisions")]
    [InlineData("""{"revisions": []}""", "data-model.md#craft-index", "/revisions")]
    [InlineData("""{"deprecated": {"at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice"}}""", "data-model.md#craft-index", "/deprecated/reason")]
    [InlineData("""{"deprecated": {"at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": ""}}""", "data-model.md#craft-index", "/deprecated/reason")]
    [InlineData("""{"deprecated": {"at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": "x", "replaced_by": []}}""", "data-model.md#craft-index", "/deprecated/replaced_by")]
    [InlineData("""{"deprecated": {"at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": "x", "replaced_by": "csp+file:///s#craft_48m7ma64yc8zsag09zsd2xr2gf"}}""", "data-model.md#craft-index", "/deprecated/replaced_by")]
    [InlineData("""{"deprecated": {"at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": "x", "replaced_by": ["csp+file:///s#craft_48m7ma64yc8zsag09zsd2xr2gf", "csp+file:///s#craft_48m7ma64yc8zsag09zsd2xr2gf"]}}""", "data-model.md#craft-index", "/deprecated/replaced_by/1")]
    [InlineData("""{"deprecated": {"at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": "x", "replaced_by": ["nope"]}}""", "data-model.md#craft-uri", "/deprecated/replaced_by/0")]
    public void CraftIndex_ReportsViolations(string patch, string rule, string jsonPointer)
    {
        var json = Patch(Index, patch);

        var errors = Invalid(CraftIndex.TryParse(json, out var index, out var e), index, e);

        Assert.Contains(errors, error => error.Rule == rule && error.JsonPointer == jsonPointer);
    }

    [Fact]
    public void CraftIndex_RejectsUnpinnedSourcesAndRevokedDeletions()
    {
        var json = Parse(Index);
        var revisions = json["revisions"]!.AsObject();
        revisions[DigestB]!["source"] = "csp+https://example.com/other#" + Id;
        revisions[DigestA]!["revoked"] = new JsonObject { ["at"] = "2026-10-02T08:00:00.000Z", ["by"] = "example.com/alice", ["reason"] = "x" };

        var errors = Invalid(CraftIndex.TryParse(json, out var index, out var e), index, e);

        Assert.Equivalent(
            new[]
            {
                ("data-model.md#revision-deletion", $"/revisions/{DigestA}/revoked"),
                ("data-model.md#craft-index", $"/revisions/{DigestB}/source"),
            },
            errors.Select(error => (error.Rule, error.JsonPointer)));
    }

    [Fact]
    public void CraftManifest_ParsesTheDocumentAndAssets()
    {
        var manifest = CraftManifest.Parse(Parse(Manifest));

        Assert.Equal(120, manifest.CraftDocumentSize);
        Assert.Equal(new string('a', 64), manifest.CraftDocumentSha256);
        var asset = Assert.Single(manifest.Assets);
        Assert.Equal("scripts/run.sh", asset.Key);
        Assert.Equal("text/x-shellscript", asset.Value.MediaType);
        Assert.True(asset.Value.Executable);
        Assert.Equal(0, asset.Value.Size);
    }

    [Fact]
    public void CraftManifest_AcceptsADocumentOnlyRevision()
    {
        var json = Parse(Manifest);
        json.Remove("assets");

        Assert.Empty(CraftManifest.Parse(json).Assets);
    }

    [Theory]
    [InlineData("""{"assets": {}}""", "/assets")]
    [InlineData("""{"assets": {"run.sh": {"sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "size": 1, "media_type": "text/plain", "executable": false}}}""", "/assets/run.sh")]
    [InlineData("""{"assets": {".git/hooks": {"sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "size": 1, "media_type": "text/plain", "executable": false}}}""", "/assets/.git~1hooks")]
    [InlineData("""{"assets": {"refs/NUL.txt": {"sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "size": 1, "media_type": "text/plain", "executable": false}}}""", "/assets/refs~1NUL.txt")]
    [InlineData("""{"assets": {"refs/a.txt": {"sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "size": 1, "media_type": "text/plain; charset=utf-8", "executable": false}}}""", "/assets/refs~1a.txt/media_type")]
    [InlineData("""{"assets": {"refs/a.txt": {"sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "size": 1, "media_type": "text/plain"}}}""", "/assets/refs~1a.txt/executable")]
    [InlineData("""{"assets": {"refs/a.txt": {"sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "size": 16777217, "media_type": "text/plain", "executable": false}}}""", "/assets/refs~1a.txt/size")]
    [InlineData("""{"craft_document": {"sha256": "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "size": 1}}""", "/craft_document/sha256")]
    [InlineData("""{"craft_document": {"sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "size": 1.5}}""", "/craft_document/size")]
    [InlineData("""{"craft_document": {"sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "size": -1}}""", "/craft_document/size")]
    [InlineData("""{"craft_document": {"sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "size": "1"}}""", "/craft_document/size")]
    [InlineData("""{"craft_document": {"sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "size": 1, "media_type": "text/markdown"}}""", "/craft_document/media_type")]
    [InlineData("""{"craft_document": null}""", "/craft_document")]
    [InlineData("""{"files": {}}""", "/files")]
    public void CraftManifest_ReportsViolations(string patch, string jsonPointer)
    {
        var json = Patch(Manifest, patch);

        var errors = Invalid(CraftManifest.TryParse(json, out var manifest, out var e), manifest, e);

        Assert.Contains(errors, error => error.Rule == "data-model.md#manifests-and-paths" && error.JsonPointer == jsonPointer);
    }

    [Fact]
    public void CraftManifest_AcceptsAnIntegralSizeWrittenWithAFraction()
    {
        var json = Patch(Manifest, """{"craft_document": {"sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "size": 1.0}}""");

        Assert.Equal(1, CraftManifest.Parse(json).CraftDocumentSize);
    }

    [Fact]
    public void CraftTombstone_ParsesTheDeletion()
    {
        var tombstone = CraftTombstone.Parse(Parse(Tombstone));

        Assert.Equal(Id, tombstone.Id.Value);
        Assert.Equal(tombstone.UpdatedAt, tombstone.Deleted.At);
        Assert.Equal("example.com/alice", tombstone.Deleted.By);
        Assert.Equal("Wrong store.", tombstone.Deleted.Reason);
    }

    [Theory]
    [InlineData("""{"deleted": {"at": "2026-10-01T08:00:00.000Z", "by": "example.com/alice"}}""", "data-model.md#craft-tombstone", "/deleted/at")]
    [InlineData("""{"deleted": {"at": "2026-10-02T08:00:00.000Z", "by": "example.com/alice", "reason": ""}}""", "data-model.md#craft-tombstone", "/deleted/reason")]
    [InlineData("""{"deleted": {"at": "2026-10-02T08:00:00.000Z", "by": "alice"}}""", "data-model.md#user-uri", "/deleted/by")]
    [InlineData("""{"revisions": {}}""", "data-model.md#craft-tombstone", "/revisions")]
    [InlineData("""{"deleted": null}""", "data-model.md#craft-tombstone", "/deleted")]
    public void CraftTombstone_ReportsViolations(string patch, string rule, string jsonPointer)
    {
        var json = Patch(Tombstone, patch);

        var errors = Invalid(CraftTombstone.TryParse(json, out var tombstone, out var e), tombstone, e);

        Assert.Contains(errors, error => error.Rule == rule && error.JsonPointer == jsonPointer);
    }

    [Fact]
    public void CraftMetadata_ParsesAndKeepsUnknownKeys()
    {
        var metadata = CraftMetadata.Parse(Parse(Metadata));

        Assert.Equal(Id, metadata.Id.Value);
        Assert.Equal(["procedure", "acme.com/rubric"], metadata.Kinds);
        Assert.Equal("api-clients__retry-with-backoff", metadata.Name);
        Assert.Single(metadata.ApplicabilityContexts);
        Assert.Empty(metadata.ExclusionContexts);
        Assert.Equal(["http"], metadata.Tags);
        Assert.Equal(1, metadata.UnknownKeyCount);
        Assert.True(metadata.ToJsonObject().ContainsKey("x-unknown"));
        Assert.Collection(
            metadata.Provenance,
            created => Assert.Equal(("created", (string?)null), (created.Action, created.Parent?.Value)),
            revised => Assert.Equal(("revised", DigestA), (revised.Action, revised.Parent?.Value)));
    }

    [Theory]
    [InlineData("""{"evidence": []}""", "data-model.md#evidence", "/evidence")]
    [InlineData("""{"funding": []}""", "data-model.md#funding", "/funding")]
    [InlineData("""{"kinds": []}""", "data-model.md#kinds", "/kinds")]
    [InlineData("""{"kinds": ["recipe"]}""", "data-model.md#kinds", "/kinds/0")]
    [InlineData("""{"kinds": ["note", "note"]}""", "data-model.md#kinds", "/kinds")]
    [InlineData("""{"kinds": ["intention", "note"]}""", "data-model.md#intentions", "/kinds")]
    [InlineData("""{"name": "Retry"}""", "data-model.md#names", "/name")]
    [InlineData("""{"description": "two\nlines"}""", "data-model.md#descriptions", "/description")]
    [InlineData("""{"description": ""}""", "data-model.md#descriptions", "/description")]
    [InlineData("""{"applicability_contexts": []}""", "data-model.md#applicability-and-exclusion-contexts", "/applicability_contexts")]
    [InlineData("""{"exclusion_contexts": [""]}""", "data-model.md#applicability-and-exclusion-contexts", "/exclusion_contexts/0")]
    [InlineData("""{"tags": ["a", "a"]}""", "data-model.md#tags", "/tags")]
    [InlineData("""{"provenance": []}""", "data-model.md#provenance", "/provenance")]
    public void CraftMetadata_ReportsViolationsWithRuleAndPointer(string patch, string rule, string jsonPointer)
    {
        var json = Patch(Metadata, patch);

        var errors = Invalid(CraftMetadata.TryParse(json, out var metadata, out var e), metadata, e);

        Assert.Contains(errors, error => error.Rule == rule && error.JsonPointer == jsonPointer);
    }

    [Theory]
    [InlineData(0, "action", "\"revised\"", "/provenance/0/action")]
    [InlineData(1, "action", "\"created\"", "/provenance/1/action")]
    [InlineData(0, "parent", "\"" + DigestA + "\"", "/provenance/0/parent")]
    [InlineData(1, "parent", "\"sha256:x\"", "/provenance/1/parent")]
    [InlineData(0, "by", "\"alice\"", "/provenance/0/by")]
    [InlineData(0, "at", "\"2026-01-15T14:32:18Z\"", "/provenance/0/at")]
    [InlineData(0, "note", "\"x\"", "/provenance/0/note")]
    [InlineData(0, "environment", "{\"csp.client.version\": \"1\"}", "/provenance/0/environment/csp.client.name")]
    [InlineData(0, "environment", "{\"csp.client.name\": \"cli\"}", "/provenance/0/environment/csp.client.version")]
    [InlineData(0, "environment", "{\"csp.client.name\": \"\", \"csp.client.version\": \"1\"}", "/provenance/0/environment/csp.client.name")]
    [InlineData(0, "environment", "{\"csp.client.name\": \"cli\", \"csp.client.version\": \"1\", \"os.type\": 1}", "/provenance/0/environment/os.type")]
    [InlineData(0, "environment", "{\"csp.client.name\": \"cli\", \"csp.client.version\": \"1\", \"x\": [1, \"a\"]}", "/provenance/0/environment/x")]
    [InlineData(0, "environment", "{\"csp.client.name\": \"cli\", \"csp.client.version\": \"1\", \"x\": null}", "/provenance/0/environment/x")]
    public void CraftMetadata_ValidatesProvenance(int index, string member, string valueJson, string jsonPointer)
    {
        var json = Parse(Metadata);
        json["provenance"]![index]![member] = JsonNode.Parse(valueJson);

        var errors = Invalid(CraftMetadata.TryParse(json, out var metadata, out var e), metadata, e);

        Assert.Contains(errors, error => error.JsonPointer == jsonPointer);
    }

    [Fact]
    public void Models_AreIsolatedFromTheCallersObject()
    {
        var json = Parse(Store);
        var metadata = StoreMetadata.Parse(json);

        json["name"] = "changed";
        var copy = metadata.ToJsonObject();
        copy["name"] = "changed-too";

        Assert.Equal("alice-dev", metadata.Name);
        Assert.Equal("alice-dev", metadata.ToJsonObject()["name"]!.GetValue<string>());
    }

    [Fact]
    public void Models_RejectNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => CraftIndex.Parse(null!));
        Assert.Throws<ArgumentNullException>(() => CraftMetadata.TryParse(null!, out _, out _));
    }

    [Fact]
    public void Sha256Digest_ReturnsARevisionDigest()
    {
        var digest = CanonicalJson.Sha256Digest(new JsonObject());

        Assert.Equal(RevisionDigest.Parse("sha256:44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a"), digest);
    }

    private static JsonObject Parse(string json) => StrictJson.ParseObject(Encoding.UTF8.GetBytes(json), int.MaxValue);

    private static JsonObject Patch(string json, string patch)
    {
        var result = Parse(json);
        foreach (var (name, value) in Parse(patch))
        {
            result[name] = value?.DeepClone();
        }

        return result;
    }

    private static IReadOnlyList<ValidationError> Invalid(bool parsed, object? result, IReadOnlyList<ValidationError> errors)
    {
        Assert.False(parsed);
        Assert.Null(result);
        Assert.NotEmpty(errors);
        return errors;
    }

    private static bool TryParseAny(JsonObject json, string resource) => resource switch
    {
        Store => StoreMetadata.TryParse(json, out _, out _),
        Index => CraftIndex.TryParse(json, out _, out _),
        Manifest => CraftManifest.TryParse(json, out _, out _),
        Tombstone => CraftTombstone.TryParse(json, out _, out _),
        _ => CraftMetadata.TryParse(json, out _, out _),
    };

    private static IReadOnlyList<ValidationError> Errors(JsonObject json, string resource)
    {
        IReadOnlyList<ValidationError> errors;
        _ = resource switch
        {
            Store => StoreMetadata.TryParse(json, out _, out errors),
            Index => CraftIndex.TryParse(json, out _, out errors),
            Manifest => CraftManifest.TryParse(json, out _, out errors),
            Tombstone => CraftTombstone.TryParse(json, out _, out errors),
            _ => CraftMetadata.TryParse(json, out _, out errors),
        };
        return errors;
    }
}
