using CraftSharingProtocol.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace CraftSharingProtocol.Mcp.Hosting;

internal static class CraftMcpServer
{
    /// <summary>Registers the tools. Shared by <c>serve</c> and the in-memory tests.</summary>
    internal static IMcpServerBuilder WithCraftTools(this IMcpServerBuilder builder) => builder.WithTools<CraftTools>().WithTools<GetCraftTool>();
}
