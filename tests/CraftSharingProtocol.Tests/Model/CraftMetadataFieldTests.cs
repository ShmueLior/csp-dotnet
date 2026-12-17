using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests.Model;

public sealed class CraftMetadataFieldTests
{
    private const string Id = "craft_4z3gq4mysx9j79mr9dby5grfgq";
    private const string DigestA = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string DigestB = "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private const string Full = $$"""
        {
          "csp_spec": "0.19.0",
          "id": "{{Id}}",
          "kinds": ["procedure"],
          "name": "retry-helper",
          "description": "Bound retries.",
          "applicability_contexts": ["Transient failures"],
          "preferences": [{ "key": "api_base_url", "acquire": "Ask the user for the gateway base URL" }],
          "effort": {
            "model_cost_usd": 1.84, "agent_duration_minutes": 6.35, "human_turn_count": 7,
            "model": { "name": "model-a" },
            "model_usage": [{ "model": { "name": "model-a" }, "input_tokens": 1000, "cache_read_tokens": 800, "cache_write_tokens": 100, "output_tokens": 5, "tool_call_count": 2, "model_response_count": 3, "model_cost_usd": 1.84 }],
            "sources": [{ "reference": "file:///sessions/a.jsonl", "window_start": "2026-01-15T13:40:00.000Z", "window_end": "2026-01-15T14:32:18.000Z" }]
          },
          "evidence": [
            { "kind": "agent_session", "at": "2026-01-15T14:30:00.000Z", "by": "example.com/alice",
              "references": [{ "type": "url", "value": "https://sessions.example.com/shared/retry" }],
              "summary": "Expected no duplicates; observed none.", "result": "success",
              "environment": { "csp.agent_host.name": "codex", "custom.empty": "" }, "allowed_audience": { "scope": "public" } },
            { "kind": "artifact", "references": [{ "type": "file", "value": "references/results.json" }], "summary": "Report.", "allowed_audience": { "scope": "organization" } },
            { "summary": "Local note." }
          ],
          "funding": [{ "url": "https://funding.example.com/alice" }],
          "related_crafts": [{ "uri": "csp+https://example.com/alice/store#craft_48m7ma64yc8zsag09zsd2xr2gf" }],
          "extensions": { "acme.com/rubric": { "value": "Use a structured interview.", "allowed_audience": { "scope": "public" } } },
          "provenance": [
            { "action": "created", "at": "2026-01-15T14:32:18.000Z", "by": "example.com/alice",
              "environment": { "csp.client.name": "cli", "csp.client.version": "0.14.0" } }
          ]
        }
        """;

    [Fact]
    public void Parse_ReadsEveryField()
    {
        var metadata = CraftMetadata.Parse(Parse(Full));

        var preference = Assert.Single(metadata.Preferences);
        Assert.Equal(("api_base_url", "Ask the user for the gateway base URL"), (preference.Key, preference.Acquire));
        var effort = metadata.Effort!;
        Assert.Equal((1.84, 6.35, 7L), (effort.ModelCostUsd, effort.AgentDurationMinutes, effort.HumanTurnCount));
        Assert.Equal("model-a", effort.Model!.Name);
        var usage = Assert.Single(effort.ModelUsages);
        Assert.Equal((1000L, 800L, 100L, 5L, 2L, 3L), (usage.InputTokens, usage.CacheReadTokens, usage.CacheWriteTokens, usage.OutputTokens, usage.ToolCallCount, usage.ModelResponseCount));
        var source = Assert.Single(effort.Sources!);
        Assert.Equal("file:///sessions/a.jsonl", source.Reference);
        Assert.Equal("2026-01-15T14:32:18.000Z", source.WindowEnd?.Value);
        Assert.Equal(3, metadata.Evidence.Count);
        Assert.Equal(("agent_session", "success", "public"), (metadata.Evidence[0].Kind, metadata.Evidence[0].Result, metadata.Evidence[0].AllowedAudience?.Scope));
        Assert.Equal("codex", metadata.Evidence[0].Environment?.GetString("csp.agent_host.name"));
        Assert.Equal(("file", "references/results.json"), (metadata.Evidence[1].References[0].Type, metadata.Evidence[1].References[0].Value));
        Assert.Null(metadata.Evidence[2].AllowedAudience);
        Assert.Equal("https://funding.example.com/alice", Assert.Single(metadata.Funding).Url);
        Assert.Equal("csp+https://example.com/alice/store#craft_48m7ma64yc8zsag09zsd2xr2gf", Assert.Single(metadata.RelatedCrafts).Value);
        Assert.Equal("Use a structured interview.", metadata.Extensions["acme.com/rubric"].Value);
        Assert.Equal(["references/results.json"], metadata.EvidenceFilePaths);
        Assert.Equal("cli", metadata.Provenance[0].Environment.ClientName);
        Assert.Equal("0.14.0", metadata.Provenance[0].Environment.ClientVersion);
    }

    [Fact]
    public void Parse_AbsentFieldsAreEmpty()
    {
        var json = Parse(Full);
        foreach (var name in new[] { "preferences", "effort", "evidence", "funding", "related_crafts", "extensions" })
        {
            json.Remove(name);
        }

        var metadata = CraftMetadata.Parse(json);

        Assert.Empty(metadata.Preferences);
        Assert.Null(metadata.Effort);
        Assert.Empty(metadata.Evidence);
        Assert.Empty(metadata.Funding);
        Assert.Empty(metadata.RelatedCrafts);
        Assert.Empty(metadata.Extensions);
    }

    [Fact]
    public void Parse_CountsUnknownTopLevelKeysAndRejectsUnknownNestedKeys()
    {
        var json = Parse(Full);
        json["x-one"] = 1;
        json["acme.com/two"] = new JsonObject();

        Assert.Equal(2, CraftMetadata.Parse(json).UnknownKeyCount);

        json["funding"]![0]!["label"] = "x";
        Assert.Contains(Errors(json), e => e.JsonPointer == "/funding/0/label");
    }

    [Theory]
    [InlineData("preferences", """[{"key": "Bad", "acquire": "x"}]""", "data-model.md#preferences", "/preferences/0/key")]
    [InlineData("preferences", """[{"key": "a", "acquire": "x"}, {"key": "a", "acquire": "y"}]""", "data-model.md#preferences", "/preferences/1/key")]
    [InlineData("preferences", """[{"key": "a", "acquire": ""}]""", "data-model.md#preferences", "/preferences/0/acquire")]
    [InlineData("preferences", """[{"key": "a"}]""", "data-model.md#preferences", "/preferences/0/acquire")]
    [InlineData("effort", """{"model_cost_usd": -1}""", "data-model.md#effort", "/effort/model_cost_usd")]
    [InlineData("effort", """{"agent_duration_minutes": 1e999}""", "data-model.md#effort", "/effort/agent_duration_minutes")]
    [InlineData("effort", """{"human_turn_count": 1.5}""", "data-model.md#effort", "/effort/human_turn_count")]
    [InlineData("effort", """{"human_turn_count": "1"}""", "data-model.md#effort", "/effort/human_turn_count")]
    [InlineData("effort", """{"model": {"name": "  "}}""", "data-model.md#effort", "/effort/model/name")]
    [InlineData("effort", """{"model_usage": [{"input_tokens": 1}]}""", "data-model.md#effort", "/effort/model_usage/0/model")]
    [InlineData("effort", """{"model_usage": [{"model": {"name": "m"}, "input_tokens": -1}]}""", "data-model.md#effort", "/effort/model_usage/0/input_tokens")]
    [InlineData("effort", """{"tokens": 1}""", "data-model.md#effort", "/effort/tokens")]
    [InlineData("effort", """{"sources": [{"reference": "x"}]}""", "data-model.md#effort", "/effort/sources/0/reference")]
    [InlineData("effort", """{"sources": [{"reference": "file:///a", "window_start": "2026-01-02T00:00:00.000Z", "window_end": "2026-01-01T00:00:00.000Z"}]}""", "data-model.md#effort", "/effort/sources/0/window_end")]
    [InlineData("evidence", "[]", "data-model.md#evidence", "/evidence")]
    [InlineData("evidence", """[{"kind": "memo", "summary": "x"}]""", "data-model.md#evidence", "/evidence/0/kind")]
    [InlineData("evidence", """[{"result": "success"}]""", "data-model.md#evidence", "/evidence/0/summary")]
    [InlineData("evidence", """[{"summary": "x", "result": "partial"}]""", "data-model.md#evidence", "/evidence/0/result")]
    [InlineData("evidence", """[{"summary": "x", "by": "alice"}]""", "data-model.md#user-uri", "/evidence/0/by")]
    [InlineData("evidence", """[{"summary": "x", "references": []}]""", "data-model.md#evidence", "/evidence/0/references")]
    [InlineData("evidence", """[{"summary": "x", "references": [{"type": "url", "value": "not a url"}]}]""", "data-model.md#evidence-references", "/evidence/0/references/0/value")]
    [InlineData("evidence", """[{"summary": "x", "references": [{"type": "file", "value": "results.json"}]}]""", "data-model.md#evidence-references", "/evidence/0/references/0/value")]
    [InlineData("evidence", """[{"summary": "x", "references": [{"type": "file", "value": "../results.json"}]}]""", "data-model.md#manifests-and-paths", "/evidence/0/references/0/value")]
    [InlineData("evidence", """[{"summary": "x", "references": [{"type": "http", "value": "https://a.example/b"}]}]""", "data-model.md#evidence-references", "/evidence/0/references/0/type")]
    [InlineData("evidence", """[{"kind": "agent_session", "summary": "x", "references": [{"type": "file", "value": "a/b"}]}]""", "data-model.md#agent-session-references", "/evidence/0/references/0/type")]
    [InlineData("evidence", """[{"summary": "x", "allowed_audience": {"scope": "public"}, "references": [{"type": "url", "value": "file:///home/a/log.txt"}]}]""", "data-model.md#evidence-references", "/evidence/0/allowed_audience")]
    [InlineData("evidence", """[{"summary": "x", "allowed_audience": {"scope": "public"}, "references": [{"type": "url", "value": "CSP+FILE://host/a"}]}]""", "data-model.md#evidence-references", "/evidence/0/allowed_audience")]
    [InlineData("evidence", """[{"summary": "x", "allowed_audience": {"scope": "world"}}]""", "data-model.md#audience", "/evidence/0/allowed_audience/scope")]
    [InlineData("evidence", """[{"summary": "x", "allowed_audience": null}]""", "data-model.md#audience", "/evidence/0/allowed_audience")]
    [InlineData("evidence", """[{"summary": "x", "environment": {}}]""", "data-model.md#environment", "/evidence/0/environment")]
    [InlineData("evidence", """[{"summary": "x", "environment": {"a": "", "b": []}}]""", "data-model.md#environment", "/evidence/0/environment")]
    [InlineData("funding", "[]", "data-model.md#funding", "/funding")]
    [InlineData("funding", """[{"url": "http://funding.example.com/a"}]""", "data-model.md#funding", "/funding/0/url")]
    [InlineData("funding", """[{"url": "https://user:pw@funding.example.com/a"}]""", "data-model.md#funding", "/funding/0/url")]
    [InlineData("funding", """[{"url": "https://funding.example.com/a b"}]""", "data-model.md#funding", "/funding/0/url")]
    [InlineData("funding", """[{}]""", "data-model.md#funding", "/funding/0/url")]
    [InlineData("related_crafts", """[{"uri": "retry-helper"}]""", "data-model.md#craft-uri", "/related_crafts/0/uri")]
    [InlineData("related_crafts", """[{"uri": "csp+file:///s#craft_48m7ma64yc8zsag09zsd2xr2gf", "note": "x"}]""", "data-model.md#related-crafts", "/related_crafts/0/note")]
    [InlineData("extensions", """{"rubric": {"value": "x"}}""", "data-model.md#extensions", "/extensions/rubric")]
    [InlineData("extensions", """{"acme.com/r": {"value": ""}}""", "data-model.md#extensions", "/extensions/acme.com~1r/value")]
    [InlineData("extensions", """{"acme.com/r": {"value": "x", "extra": 1}}""", "data-model.md#extensions", "/extensions/acme.com~1r/extra")]
    [InlineData("extensions", """{"acme.com/r": "x"}""", "data-model.md#extensions", "/extensions/acme.com~1r")]
    public void Parse_ReportsViolationsWithRuleAndPointer(string field, string valueJson, string rule, string jsonPointer)
    {
        var json = Parse(Full);
        json[field] = JsonNode.Parse(valueJson);

        Assert.Contains(Errors(json), e => e.Rule == rule && e.JsonPointer == jsonPointer);
    }

    [Fact]
    public void Parse_RejectsExtensionValuesOverTheByteLimit()
    {
        var json = Parse(Full);
        json["extensions"] = new JsonObject { ["acme.com/r"] = new JsonObject { ["value"] = new string('é', 4097) } };

        Assert.Contains(Errors(json), e => e.JsonPointer == "/extensions/acme.com~1r/value");
    }

    [Fact]
    public void Parse_RejectsProvenanceOutOfOrder()
    {
        var json = Parse(Full);
        json["provenance"]!.AsArray().Add(JsonNode.Parse($$"""
            { "action": "revised", "at": "2026-01-01T00:00:00.000Z", "by": "example.com/alice", "parent": "{{DigestA}}",
              "environment": { "csp.client.name": "cli", "csp.client.version": "1" } }
            """));

        Assert.Contains(Errors(json), e => e.JsonPointer == "/provenance/1/at");
    }

    [Theory]
    [InlineData("https://example.com/a")]
    [InlineData("https://example.com:8443/a?q=1#f")]
    [InlineData("HTTPS://user@example.com/a")]
    [InlineData("urn:isbn:0451450523")]
    [InlineData("mailto:alice@example.com")]
    [InlineData("claude-session:abc123")]
    [InlineData("file:///home/alice/s.jsonl")]
    [InlineData("csp+file://host/path")]
    [InlineData("https://[2001:db8::1]/a")]
    public void EvidenceUrl_AcceptsAbsoluteUrls(string url)
    {
        var json = Parse(Full);
        json["evidence"] = JsonNode.Parse($$"""[{"summary": "x", "references": [{"type": "url", "value": "{{url}}"}]}]""");

        Assert.True(CraftMetadata.TryParse(json, out _, out var errors), string.Join("; ", errors));
    }

    [Theory]
    [InlineData("example.com/a")]
    [InlineData("https:///a")]
    [InlineData("https://")]
    [InlineData("https:")]
    [InlineData("custom://")]
    [InlineData("custom://?q")]
    [InlineData("file:relative/path")]
    [InlineData("file://host")]
    [InlineData("https://exa mple.com/a")]
    [InlineData("1https://example.com")]
    public void EvidenceUrl_RejectsOtherText(string url)
    {
        var json = Parse(Full);
        json["evidence"] = JsonNode.Parse($$"""[{"summary": "x", "references": [{"type": "url", "value": "{{url}}"}]}]""");

        Assert.False(CraftMetadata.TryParse(json, out _, out _));
    }

    [Fact]
    public void Environment_AllowsEmptyAttributesNextToAMeaningfulOne()
    {
        var json = Parse(Full);
        json["provenance"]![0]!["environment"]!["custom.empty"] = "";
        json["provenance"]![0]!["environment"]!["custom.list"] = new JsonArray();
        json["provenance"]![0]!["environment"]!["custom.flags"] = new JsonArray(true, false);

        Assert.True(CraftMetadata.TryParse(json, out var metadata, out _));
        Assert.True(metadata!.Provenance[0].Environment.ToJsonObject().ContainsKey("custom.flags"));
    }

    [Fact]
    public void ParsePublished_AcceptsAFullyAudienceScopedDocument()
    {
        var json = Parse(Full);
        json["effort"]!.AsObject().Remove("sources");
        json["evidence"]!.AsArray().RemoveAt(2);
        json["evidence"]![1]!["references"] = JsonNode.Parse("""[{"type": "file", "value": "references/results.json"}]""");

        var metadata = CraftMetadata.ParsePublished(json);

        Assert.Null(metadata.Effort!.Sources);
    }

    [Theory]
    [InlineData("effort", """{"sources": []}""", "/effort/sources")]
    [InlineData("evidence", """[{"summary": "x"}]""", "/evidence/0/allowed_audience")]
    [InlineData("extensions", """{"acme.com/r": {"value": "x"}}""", "/extensions/acme.com~1r/allowed_audience")]
    public void ParsePublished_EnforcesThePublicationBoundaries(string field, string valueJson, string jsonPointer)
    {
        var json = Parse(Full);
        json[field] = JsonNode.Parse(valueJson);

        Assert.False(CraftMetadata.TryParsePublished(json, out var metadata, out var errors));
        Assert.Null(metadata);
        Assert.Contains(errors, e => e.JsonPointer == jsonPointer);
        Assert.Throws<ResourceValidationException>(() => CraftMetadata.ParsePublished(json));
    }

    [Fact]
    public void ParsePublished_RejectsLocalSources()
    {
        Assert.False(CraftMetadata.TryParsePublished(Parse(Full), out _, out var errors));
        Assert.Contains(errors, e => e.JsonPointer == "/effort/sources" && e.Rule == "data-model.md#publication-boundaries");
    }

    [Fact]
    public void CheckAncestry_AcceptsADirectRevision()
    {
        var (parent, child) = Revision();

        Assert.Empty(child.CheckAncestry(parent, RevisionDigest.Parse(DigestA)));
    }

    [Fact]
    public void CheckAncestry_IgnoresEvidence()
    {
        var (parent, child) = Revision(c => c.Remove("evidence"));

        Assert.Empty(child.CheckAncestry(parent, RevisionDigest.Parse(DigestA)));
    }

    [Fact]
    public void CheckAncestry_ReportsEachBrokenRule()
    {
        var (parent, wrongId) = Revision(c => c["id"] = "craft_48m7ma64yc8zsag09zsd2xr2gf");
        Assert.Contains(wrongId.CheckAncestry(parent, RevisionDigest.Parse(DigestA)), e => e.JsonPointer == "/id");

        var (_, rewritten) = Revision(c => c["provenance"]![0]!["by"] = "example.com/bob");
        Assert.Contains(rewritten.CheckAncestry(parent, RevisionDigest.Parse(DigestA)), e => e.JsonPointer == "/provenance/0");

        var (_, wrongParent) = Revision(c => c["provenance"]![1]!["parent"] = DigestB);
        Assert.Contains(wrongParent.CheckAncestry(parent, RevisionDigest.Parse(DigestA)), e => e.JsonPointer == "/provenance/1/parent");

        Assert.Contains(parent.CheckAncestry(parent, RevisionDigest.Parse(DigestA)), e => e.JsonPointer == "/provenance");
        Assert.Throws<ArgumentNullException>(() => parent.CheckAncestry(null!, RevisionDigest.Parse(DigestA)));
    }

    private static (CraftMetadata Parent, CraftMetadata Child) Revision(Action<JsonObject>? change = null)
    {
        var parentJson = Parse(Full);
        var childJson = Parse(Full);
        childJson["provenance"]!.AsArray().Add(JsonNode.Parse($$"""
            { "action": "revised", "at": "2026-02-01T00:00:00.000Z", "by": "example.com/alice", "parent": "{{DigestA}}",
              "environment": { "csp.client.name": "cli", "csp.client.version": "1" } }
            """));
        childJson["evidence"]!.AsArray().RemoveAt(2);
        change?.Invoke(childJson);
        return (CraftMetadata.Parse(parentJson), CraftMetadata.Parse(childJson));
    }

    private static IReadOnlyList<ValidationError> Errors(JsonObject json)
    {
        Assert.False(CraftMetadata.TryParse(json, out var metadata, out var errors));
        Assert.Null(metadata);
        return errors;
    }

    private static JsonObject Parse(string json) => StrictJson.ParseObject(Encoding.UTF8.GetBytes(json), int.MaxValue);
}
