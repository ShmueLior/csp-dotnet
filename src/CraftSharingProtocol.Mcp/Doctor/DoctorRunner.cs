using CraftSharingProtocol.Mcp.Backend;
using CraftSharingProtocol.Mcp.Config;
using CraftSharingProtocol.Mcp.Text;

namespace CraftSharingProtocol.Mcp.Doctor;

/// <summary>Checks the config and every configured store. Returns the number of errors.</summary>
internal static class DoctorRunner
{
    internal static async Task<int> RunAsync(string configPath, Func<McpConfig, ICraftStoreBackend> backendFactory, TextWriter output, CancellationToken cancellationToken)
    {
        var errors = 0;
        var warnings = 0;
        output.WriteLine("craft-sharing-mcp doctor");

        McpConfig config;
        try
        {
            config = McpConfig.Load(configPath);
        }
        catch (ConfigException e)
        {
            output.WriteLine($"ERROR config {configPath}");
            foreach (var message in e.Errors)
            {
                output.WriteLine($"  {message}");
            }

            output.WriteLine("Result: 1 error(s), 0 warning(s).");
            return 1;
        }

        output.WriteLine($"OK    config {config.SourcePath} ({config.Stores.Count} store(s))");
        var backend = backendFactory(config);

        foreach (var store in config.Stores)
        {
            try
            {
                var info = await backend.DescribeStoreAsync(store, cancellationToken).ConfigureAwait(false);
                output.WriteLine($"OK    store {store.Value} resolves to {info.Uri.Value}, name {UntrustedText.Literal(info.Name)}");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                errors++;
                output.WriteLine($"ERROR store {store.Value}: {UntrustedText.Sanitize(e.Message)}");
            }

            if (CheckOpenMode(store, output))
            {
                warnings++;
            }
        }

        output.WriteLine($"Result: {errors} error(s), {warnings} warning(s).");
        return errors;
    }

    private static bool CheckOpenMode(CraftSharingProtocol.Identifiers.StoreUri store, TextWriter output)
    {
        if (OperatingSystem.IsWindows() || !FileStoreLocation.TryGetPath(store, out var path) || !Directory.Exists(path))
        {
            return false;
        }

        try
        {
            const UnixFileMode other = UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            var mode = File.GetUnixFileMode(path);
            if ((mode & other) != 0)
            {
                output.WriteLine($"WARN  store {store.Value}: directory mode {Convert.ToString((int)mode, 8)} is open to other users. Run chmod o-rwx on it.");
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"WARN  store {store.Value}: cannot read directory mode: {e.Message}");
            return true;
        }

        return false;
    }
}
