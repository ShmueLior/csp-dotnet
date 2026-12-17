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
    public async Task Tools_AreReadOnlyNonDestructiveAndHaveOutputSchema()
    {
        await using var probe = await ToolTests.StartAsync(new FakeBackend(), FakeBackend.Store("a"));
        var tools = await probe.Client.ListToolsAsync();

        Assert.Equal(["csp_list_stores", "csp_search_crafts"], tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        foreach (var tool in tools)
        {
            Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint);
            Assert.NotNull(tool.ProtocolTool.OutputSchema);
        }
    }
}
