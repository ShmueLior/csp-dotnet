using System.Text.Json.Nodes;
using CraftSharingProtocol.Backends;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests.Backends;

/// <summary>
/// Replays the MINIMAL.md "Read one Craft" flow (spec 0.19.0): discover, resolve, then a pinned fetch whose response
/// is the published "Fetch response" byte for byte.
/// </summary>
/// <remarks>
/// The published example is not self-consistent: its revision digest (2968a53c...) is not the SHA-256 of the RFC 8785
/// manifest it shows (that is 9526c8d7..., see FetchProjectionTests), and its index_digest (ed2e8b96...) is not the
/// digest of the index it shows. A verifying client must reject it as published. With both digests recomputed, the
/// same response verifies, and the deprecated Craft is allowed with a warning.
/// </remarks>
public sealed class MinimalGoldenTests
{
    private const string PublishedDigest = "sha256:2968a53ca4e4204ade33c197f21dea72e49a75603efd996a3997bd1e63c91e5c";
    private const string ManifestDigest = "sha256:9526c8d70da8a8bb01b41f8f6e09bee063531e67acb42c95402ed2647c35d346";
    private const string StoreValue = "csp+https://github.com/example/store";

    private const string FetchResponse = """
        {
          "jsonrpc": "2.0",
          "id": 3,
          "result": {
            "craft": {
              "revision": {
                "digest": "sha256:2968a53ca4e4204ade33c197f21dea72e49a75603efd996a3997bd1e63c91e5c",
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
              },
              "index": {
                "csp_spec": "0.19.0",
                "id": "craft_4z3gq4mysx9j79mr9dby5grfgq",
                "default_revision_digest": "sha256:f95cef4531ae2df99d463981e0c5281802874fe46aa57514aca820ff41c261d3",
                "updated_at": "2026-09-22T13:07:00.000Z",
                "deprecated": {
                  "at": "2026-09-22T13:07:00.000Z",
                  "by": "github.com/alice",
                  "reason": "Maintenance paused"
                },
                "revisions": {
                  "sha256:2968a53ca4e4204ade33c197f21dea72e49a75603efd996a3997bd1e63c91e5c": {
                    "published_at": "2026-09-21T13:07:00.000Z",
                    "by": "github.com/alice"
                  },
                  "sha256:f95cef4531ae2df99d463981e0c5281802874fe46aa57514aca820ff41c261d3": {
                    "published_at": "2026-09-22T11:07:00.000Z",
                    "by": "github.com/alice"
                  }
                }
              },
              "index_digest": "sha256:ed2e8b9699e2df724d2c1b4ec7ae74228b0e0afa639c0554b5e1b74b359ee67f"
            }
          }
        }
        """;

    [Fact]
    public async Task PublishedResponse_IsRejected()
    {
        var (_, error) = await ReplayAsync(PublishedDigest, FetchResponse);

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, error!.Code);
        Assert.Contains("index_digest", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishedRevision_WithRecomputedIndexDigest_FailsDigestVerification()
    {
        var response = JsonNode.Parse(FetchResponse)!.AsObject();
        RecomputeIndexDigest(response);

        var (_, error) = await ReplayAsync(PublishedDigest, response.ToJsonString());

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, error!.Code);
        Assert.Contains("Digest verification failed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecomputedDigests_VerifyAndWarnForDeprecation()
    {
        var response = JsonNode.Parse(FetchResponse.Replace(PublishedDigest, ManifestDigest, StringComparison.Ordinal))!.AsObject();
        RecomputeIndexDigest(response);

        var (result, error) = await ReplayAsync(ManifestDigest, response.ToJsonString());

        Assert.Null(error);
        Assert.Equal(ManifestDigest, result!.Digest.Value);
        Assert.Equal("retry-helper", result.Revision.Metadata.Name);
        Assert.Equal("Retry carefully.\n", result.Revision.Body);
        Assert.Equal(385, result.Revision.Manifest.Manifest.CraftDocumentSize);
        Assert.Equal("sha256:f95cef4531ae2df99d463981e0c5281802874fe46aa57514aca820ff41c261d3", result.Index.DefaultRevisionDigest.Value);
        Assert.Equal(LifecycleDecision.AllowedWithWarning, result.Lifecycle.Decision);
        Assert.Equal(LifecycleLabels.Deprecated, result.Lifecycle.Label);
        Assert.Equal("Maintenance paused", result.Lifecycle.UntrustedReason);
    }

    private static void RecomputeIndexDigest(JsonObject response)
    {
        var craft = response["result"]!["craft"]!;
        craft["index_digest"] = CanonicalJson.Sha256Digest(craft["index"]).Value;
    }

    private static async Task<(CraftFetchResult? Result, CraftStoreException? Error)> ReplayAsync(string digest, string fetchResponse)
    {
        var store = StoreUri.Parse(StoreValue);
        var metadata = new JsonObject
        {
            ["uri"] = StoreValue,
            ["name"] = "example-store",
            ["description"] = "Example store from MINIMAL.md.",
            ["guidelines"] = "Keep crafts short.",
            ["tags"] = new JsonArray("examples"),
            ["curator"] = new JsonObject { ["uri"] = "github.com/example" },
        };
        var withSpec = (JsonObject)metadata.DeepClone();
        withSpec["csp_spec"] = "0.19.0";
        var metadataDigest = StoreMetadata.Parse(withSpec).Digest.Value;

        await using var server = new FileStoreServer(new FileCraftStore([]))
        {
            Tamper = (method, p, response) => method switch
            {
                "stores/resolve" => new JsonObject
                {
                    ["result"] = new JsonObject { ["store"] = new JsonObject { ["metadata"] = metadata.DeepClone(), ["metadata_digest"] = metadataDigest } },
                },
                "crafts/fetch" => new JsonObject { ["result"] = JsonNode.Parse(fetchResponse)!["result"]!.DeepClone() },
                _ => response,
            },
        };
        await using var backend = await server.ConnectAsync(FileStoreServer.Registration("csp+https://github.com/example/"));

        Assert.Equal(StoreValue, backend.Resolve(store).Uri.Value);
        try
        {
            return (backend.Fetch(CraftUri.Parse($"{StoreValue}#craft_4z3gq4mysx9j79mr9dby5grfgq@{digest}")), null);
        }
        catch (CraftStoreException ex)
        {
            return (null, ex);
        }
        finally
        {
            Assert.Equal(["rpc.discover", "stores/resolve", "crafts/fetch"], server.Calls);
        }
    }
}
