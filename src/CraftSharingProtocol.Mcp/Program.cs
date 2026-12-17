using System.CommandLine;
using CraftSharingProtocol.Mcp.Backend;
using CraftSharingProtocol.Mcp.Config;
using CraftSharingProtocol.Mcp.Doctor;
using CraftSharingProtocol.Mcp.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CraftSharingProtocol.Mcp;

internal static class Program
{
    private static Task<int> Main(string[] args) =>
        RunAsync(args, () => new NotWiredBackend(), Console.Out, Console.Error, CancellationToken.None);

    /// <summary>Runs the command line. The backend factory is replaced in tests, and by the native reader later.</summary>
    internal static Task<int> RunAsync(
        string[] args,
        Func<ICraftStoreBackend> backendFactory,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        var configOption = new Option<string?>("--config")
        {
            Description = $"Path to the config file. Default: ${McpConfig.EnvironmentVariable} or {McpConfig.DefaultPath()}.",
            Recursive = true,
        };

        var serve = new Command("serve", "Run the MCP server over stdio.");
        serve.SetAction((parseResult, ct) => ServeAsync(parseResult.GetValue(configOption), backendFactory, error, ct));

        var doctor = new Command("doctor", "Check the config and each configured store.");
        doctor.SetAction((parseResult, ct) => DoctorAsync(parseResult.GetValue(configOption), backendFactory, output, error, ct));

        var root = new RootCommand("craft-sharing-mcp: read-only MCP server for Craft Sharing Protocol stores.")
        {
            serve,
            doctor,
        };
        root.Options.Add(configOption);

        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = output, Error = error }, cancellationToken);
    }

    private static async Task<int> DoctorAsync(string? configOption, Func<ICraftStoreBackend> backendFactory, TextWriter output, TextWriter error, CancellationToken ct)
    {
        try
        {
            var errors = await DoctorRunner.RunAsync(McpConfig.ResolvePath(configOption), backendFactory(), output, ct).ConfigureAwait(false);
            return errors == 0 ? 0 : 1;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await error.WriteLineAsync($"doctor failed: {e.Message}").ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> ServeAsync(string? configOption, Func<ICraftStoreBackend> backendFactory, TextWriter error, CancellationToken ct)
    {
        McpConfig config;
        try
        {
            config = McpConfig.Load(McpConfig.ResolvePath(configOption));
        }
        catch (ConfigException e)
        {
            foreach (var message in e.Errors)
            {
                await error.WriteLineAsync($"config error: {message}").ConfigureAwait(false);
            }

            return 1;
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace); // stdout is MCP framing
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton(backendFactory());
        builder.Services.AddMcpServer(options => options.ServerInfo = new() { Name = "craft-sharing-mcp", Version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0" })
            .WithStdioServerTransport()
            .WithCraftTools();

        using var host = builder.Build();
        await host.RunAsync(ct).ConfigureAwait(false);
        return 0;
    }
}
