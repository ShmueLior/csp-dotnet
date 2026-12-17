#pragma warning disable xUnit1051 // in-memory calls finish quickly; the probe host owns cancellation
using McpProbe;
using McpProbe.Linting;
using McpProbe.Assertions;
using McpProbe.Snapshots;

namespace CraftSharingProtocol.Mcp.Tests;

public sealed class ToolSurfaceTests
{
    [Fact]
    public async Task ToolSurface_MatchesCommittedSnapshot()
    {
        await using var probe = await ToolTests.StartAsync(new FakeBackend(), FakeBackend.Store("a"));
        await probe.VerifyToolSnapshotAsync();
    }

    [Fact]
    public async Task ToolDescriptions_PassLint()
    {
        await using var probe = await ToolTests.StartAsync(new FakeBackend(), FakeBackend.Store("a"));
        var report = await probe.LintToolsAsync();
        report.ThrowIfFailed();
    }

    [Fact]
    public async Task Tools_AreNonDestructiveWithOutputSchema_AndOnlyGetCraftWrites()
    {
        await using var probe = await ToolTests.StartAsync(new FakeBackend(), FakeBackend.Store("a"));
        var tools = await probe.Client.ListToolsAsync();

        Assert.Equal(["csp_get_craft", "csp_list_stores", "csp_search_crafts"], tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        foreach (var tool in tools)
        {
            // csp_get_craft appends to the approval ledger, so it is not read-only.
            Assert.Equal(tool.Name != "csp_get_craft", tool.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint);
            Assert.NotNull(tool.ProtocolTool.OutputSchema);
        }
    }

    [Fact]
    public async Task NoTool_LetsTheModelApproveOrConfirm()
    {
        // Approval is a human action through elicitation or the review CLI, never a tool call the model can make.
        string[] forbidden = ["approve", "approval", "confirm", "consent", "accept", "allow", "review", "ledger", "audit", "grant", "trust"];
        await using var probe = await ToolTests.StartAsync(new FakeBackend(), FakeBackend.Store("a"));
        var tools = await probe.Client.ListToolsAsync();

        Assert.Equal(3, tools.Count);
        foreach (var tool in tools)
        {
            Assert.DoesNotContain(forbidden, f => tool.Name.Contains(f, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(tool.Name != "csp_get_craft", tool.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint);
            var properties = tool.ProtocolTool.InputSchema.TryGetProperty("properties", out var p) ? p.EnumerateObject().Select(o => o.Name).ToList() : [];
            foreach (var property in properties)
            {
                Assert.DoesNotContain(forbidden, f => property.Contains(f, StringComparison.OrdinalIgnoreCase));
            }
        }

        var getCraft = tools.Single(t => t.Name == "csp_get_craft");
        Assert.Equal(["craft_uri"], getCraft.ProtocolTool.InputSchema.GetProperty("properties").EnumerateObject().Select(o => o.Name));
    }
}
