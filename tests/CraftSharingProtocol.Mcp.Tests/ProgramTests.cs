using CraftSharingProtocol.Spec;

namespace CraftSharingProtocol.Mcp.Tests;

public sealed class ProgramTests
{
    [Fact]
    public void Placeholder_NamesTheCommandAndSpecVersion()
    {
        Assert.Contains("craft-sharing-mcp", Program.NotImplementedMessage, StringComparison.Ordinal);
        Assert.Contains(CspSpecification.Version, Program.NotImplementedMessage, StringComparison.Ordinal);
    }
}
