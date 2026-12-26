using System.CommandLine;
using CraftSharingProtocol.Mcp.Approval;
using CraftSharingProtocol.Mcp.Backend;
using CraftSharingProtocol.Mcp.Config;
using CraftSharingProtocol.Mcp.Doctor;
using CraftSharingProtocol.Mcp.Hosting;
using CraftSharingProtocol.Mcp.Review;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CraftSharingProtocol.Mcp;

/// <summary>What the commands need from the outside world. Tests replace each part.</summary>
internal sealed record CliServices(
    Func<McpConfig, ICraftStoreBackend> Backend,
    Func<ICraftAuditGate> Ledger,
    TextReader Input,
    Func<bool> IsInputRedirected)
{
    /// <summary>The real store reader, the ledger under LocalApplicationData/csp-dotnet/ and the console.</summary>
    internal static CliServices Default() => new(
        FileStoreBackend.Create,
        () => new ApprovalLedger(ApprovalLedger.DefaultPath()),
        Console.In,
        () => Console.IsInputRedirected);
}

internal static class Program
{
    private static Task<int> Main(string[] args) =>
        RunAsync(args, CliServices.Default(), Console.Out, Console.Error, CancellationToken.None);

    /// <summary>Runs the command line.</summary>
    internal static Task<int> RunAsync(
        string[] args,
        CliServices services,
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
        serve.SetAction((parseResult, ct) => ServeAsync(parseResult.GetValue(configOption), services, error, ct));

        var doctor = new Command("doctor", "Check the config and each configured store.");
        doctor.SetAction((parseResult, ct) => DoctorAsync(parseResult.GetValue(configOption), services.Backend, output, error, ct));

        var craftArgument = new Argument<string>("craft-uri") { Description = "The pinned CraftUri, with the full revision digest." };
        var review = new Command("review", "Review the full CRAFT.md of one pinned craft in this terminal and approve it for agent use.")
        {
            craftArgument,
        };
        review.SetAction((parseResult, ct) => ReviewAsync(parseResult.GetValue(configOption), parseResult.GetValue(craftArgument)!, services, output, error, ct));

        var root = new RootCommand("craft-sharing-mcp: read-only MCP server for Craft Sharing Protocol stores.")
        {
            serve,
            doctor,
            review,
        };
        root.Options.Add(configOption);

        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = output, Error = error }, cancellationToken);
    }

    private static async Task<int> ReviewAsync(string? configOption, string craft, CliServices services, TextWriter output, TextWriter error, CancellationToken ct)
    {
        // Check the terminal before anything else, so a redirected stdin never reaches the store or the ledger.
        if (services.IsInputRedirected())
        {
            await error.WriteLineAsync(ApprovalText.RedirectedInput.AsMemory(), ct).ConfigureAwait(false);
            return 2;
        }

        McpConfig config;
        try
        {
            config = McpConfig.Load(McpConfig.ResolvePath(configOption));
        }
        catch (ConfigException e)
        {
            foreach (var message in e.Errors)
            {
                await error.WriteLineAsync($"config error: {message}".AsMemory(), ct).ConfigureAwait(false);
            }

            return 1;
        }

        return await ReviewCommand.RunAsync(craft, config, services.Backend(config), services.Ledger(), services.Input, inputRedirected: false, output, error, ct).ConfigureAwait(false);
    }

    private static async Task<int> DoctorAsync(string? configOption, Func<McpConfig, ICraftStoreBackend> backendFactory, TextWriter output, TextWriter error, CancellationToken ct)
    {
        try
        {
            var errors = await DoctorRunner.RunAsync(McpConfig.ResolvePath(configOption), backendFactory, output, ct).ConfigureAwait(false);
            return errors == 0 ? 0 : 1;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await error.WriteLineAsync($"doctor failed: {e.Message}".AsMemory(), ct).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> ServeAsync(string? configOption, CliServices services, TextWriter error, CancellationToken ct)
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
                await error.WriteLineAsync($"config error: {message}".AsMemory(), ct).ConfigureAwait(false);
            }

            return 1;
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace); // stdout is MCP framing
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton(services.Backend(config));
        builder.Services.AddSingleton(services.Ledger());
        builder.Services.AddMcpServer(options => options.ServerInfo = new() { Name = "craft-sharing-mcp", Version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0" })
            .WithStdioServerTransport()
            .WithCraftTools();

        using var host = builder.Build();
        await host.RunAsync(ct).ConfigureAwait(false);
        return 0;
    }
}
