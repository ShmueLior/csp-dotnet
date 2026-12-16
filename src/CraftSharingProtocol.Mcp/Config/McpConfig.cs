using System.Text.Json;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Mcp.Config;

/// <summary>The validated server configuration: the only stores the tools may touch.</summary>
internal sealed record McpConfig(IReadOnlyList<StoreUri> Stores, string? StatePath, string SourcePath)
{
    /// <summary>Environment variable that names the config file when <c>--config</c> is not given.</summary>
    internal const string EnvironmentVariable = "CRAFT_SHARING_MCP_CONFIG";

    /// <summary>The default config path under LocalApplicationData/csp-dotnet/.</summary>
    internal static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "csp-dotnet", "config.json");

    /// <summary>Picks the config path: <c>--config</c>, then the environment variable, then the default.</summary>
    internal static string ResolvePath(string? option) =>
        !string.IsNullOrWhiteSpace(option) ? option
        : Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } fromEnv ? fromEnv
        : DefaultPath();

    /// <summary>True when the URI is one of the configured stores.</summary>
    internal bool Contains(StoreUri store) => Stores.Contains(store);

    /// <summary>Reads and validates a config file.</summary>
    /// <exception cref="ConfigException">The file is missing, unreadable or invalid.</exception>
    internal static McpConfig Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ConfigException([$"Cannot read config file '{path}': {e.Message}"]);
        }

        return Parse(text, path);
    }

    /// <summary>Parses and validates config text. Collects every problem before failing.</summary>
    /// <exception cref="ConfigException">The text is not a valid config.</exception>
    internal static McpConfig Parse(string json, string sourcePath)
    {
        var errors = new List<string>();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
            });
        }
        catch (JsonException e)
        {
            throw new ConfigException([$"Config is not valid JSON: {e.Message}"]);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new ConfigException(["Config must be a JSON object."]);
            }

            var stores = new List<StoreUri>();
            string? statePath = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var sawStores = false;

            foreach (var property in root.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    errors.Add($"Duplicate field '{property.Name}'.");
                    continue;
                }

                switch (property.Name)
                {
                    case "stores":
                        sawStores = true;
                        ReadStores(property.Value, stores, errors);
                        break;
                    case "statePath":
                        statePath = ReadStatePath(property.Value, errors);
                        break;
                    default:
                        errors.Add($"Unknown field '{property.Name}'. Allowed fields: stores, statePath.");
                        break;
                }
            }

            if (!sawStores)
            {
                errors.Add("Missing required field 'stores'.");
            }

            if (errors.Count > 0)
            {
                throw new ConfigException(errors);
            }

            return new McpConfig(stores, statePath, sourcePath);
        }
    }

    private static void ReadStores(JsonElement value, List<StoreUri> stores, List<string> errors)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            errors.Add("'stores' must be an array of csp+file StoreUri strings.");
            return;
        }

        var index = 0;
        var seenUris = new HashSet<StoreUri>();
        foreach (var item in value.EnumerateArray())
        {
            var where = $"stores[{index++}]";
            if (item.ValueKind != JsonValueKind.String)
            {
                errors.Add($"{where} must be a string.");
                continue;
            }

            var text = item.GetString();
            if (!StoreUri.TryParse(text, out var uri))
            {
                errors.Add($"{where} is not a valid StoreUri: '{text}'.");
            }
            else if (uri.Scheme != "csp+file")
            {
                errors.Add($"{where} uses scheme '{uri.Scheme}'. Only csp+file stores are supported.");
            }
            else if (!seenUris.Add(uri))
            {
                errors.Add($"{where} duplicates another store: '{uri.Value}'.");
            }
            else
            {
                stores.Add(uri);
            }
        }

        if (index == 0)
        {
            errors.Add("'stores' must list at least one store.");
        }
    }

    private static string? ReadStatePath(JsonElement value, List<string> errors)
    {
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            errors.Add("'statePath' must be a non-empty string.");
            return null;
        }

        var path = value.GetString()!;
        if (!Path.IsPathFullyQualified(path))
        {
            errors.Add($"'statePath' must be an absolute path: '{path}'.");
            return null;
        }

        return path;
    }
}

/// <summary>Config problems, one message each.</summary>
internal sealed class ConfigException : Exception
{
    internal ConfigException(IReadOnlyList<string> errors)
        : base(string.Join(" ", errors))
    {
        Errors = errors;
    }

    internal IReadOnlyList<string> Errors { get; }
}
