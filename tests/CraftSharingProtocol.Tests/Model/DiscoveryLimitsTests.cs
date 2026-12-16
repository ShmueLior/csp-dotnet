using System.Text.Json.Nodes;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests.Model;

public sealed class DiscoveryLimitsTests
{
    [Fact]
    public void Parse_ReadsBothLimits()
    {
        var limits = DiscoveryLimits.Parse((JsonObject)JsonNode.Parse("""{ "max_message_bytes": 268435456, "max_batch_items": 64 }""")!);

        Assert.Equal(268435456, limits.MaxMessageBytes);
        Assert.Equal(64, limits.MaxBatchItems);
    }

    [Fact]
    public void Parse_AcceptsTheBounds()
    {
        Assert.True(DiscoveryLimits.TryParse((JsonObject)JsonNode.Parse("""{ "max_message_bytes": 1, "max_batch_items": 9007199254740991 }""")!, out var limits, out _));
        Assert.Equal(9007199254740991, limits.MaxBatchItems);
    }

    [Theory]
    [InlineData("""{ "max_batch_items": 64 }""", "/max_message_bytes")]
    [InlineData("""{ "max_message_bytes": 1 }""", "/max_batch_items")]
    [InlineData("""{ "max_message_bytes": 1, "max_batch_items": 0 }""", "/max_batch_items")]
    [InlineData("""{ "max_message_bytes": -1, "max_batch_items": 1 }""", "/max_message_bytes")]
    [InlineData("""{ "max_message_bytes": 1.5, "max_batch_items": 1 }""", "/max_message_bytes")]
    [InlineData("""{ "max_message_bytes": "1", "max_batch_items": 1 }""", "/max_message_bytes")]
    [InlineData("""{ "max_message_bytes": 1, "max_batch_items": 9007199254740992 }""", "/max_batch_items")]
    [InlineData("""{ "max_message_bytes": 1, "max_batch_items": 1, "max_files": 5 }""", "/max_files")]
    public void TryParse_ReportsRuleAndPointer(string json, string expectedPointer)
    {
        Assert.False(DiscoveryLimits.TryParse((JsonObject)JsonNode.Parse(json)!, out var limits, out var errors));
        Assert.Null(limits);
        var error = Assert.Single(errors);
        Assert.Equal(expectedPointer, error.JsonPointer);
        Assert.Equal("protocol.md#rpc-discover", error.Rule);
        Assert.Throws<ResourceValidationException>(() => DiscoveryLimits.Parse((JsonObject)JsonNode.Parse(json)!));
    }
}
