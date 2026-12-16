using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.State;

namespace CraftSharingProtocol.Backends;

/// <summary>
/// A <c>StdioRegistration</c> (schemas/backend_registration.schema.json): URI prefixes and the trusted command
/// that starts the backend. The command runs directly, without a shell.
/// </summary>
public sealed class StdioBackendRegistration : BackendRegistration
{
    /// <summary>Creates a registration.</summary>
    /// <param name="uriPrefixes">Normalized URI prefixes ending in <c>/</c>.</param>
    /// <param name="command">The program followed by its arguments. At least one nonempty item.</param>
    /// <exception cref="ArgumentException">A prefix or the command is invalid.</exception>
    public StdioBackendRegistration(IEnumerable<string> uriPrefixes, IEnumerable<string> command)
        : base(uriPrefixes)
    {
        ArgumentNullException.ThrowIfNull(command);
        var items = command.ToArray();
        if (items.Length == 0 || items.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("The command needs a program and nonempty arguments.", nameof(command));
        }

        Command = items;
    }

    /// <summary>The program followed by its arguments.</summary>
    public IReadOnlyList<string> Command { get; }

    /// <summary>The working directory for the backend process, or <see langword="null"/> for the current one.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Reads a registration object: <c>{"uri_prefixes": [...], "transport": "stdio", "command": [...]}</c>.
    /// Unknown members are rejected. HTTP registrations are not supported.
    /// </summary>
    /// <param name="json">The registration object.</param>
    /// <returns>The registration.</returns>
    /// <exception cref="FormatException">The object is not a valid stdio registration.</exception>
    public static StdioBackendRegistration FromJson(JsonObject json)
    {
        ArgumentNullException.ThrowIfNull(json);
        foreach (var (key, _) in json)
        {
            if (key is not ("uri_prefixes" or "transport" or "command"))
            {
                throw new FormatException($"Unknown registration member '{key}'.");
            }
        }

        var transport = Text(json["transport"], "/transport");
        if (transport != "stdio")
        {
            throw new FormatException($"Unsupported registration transport '{transport}': only stdio is supported.");
        }

        var prefixes = Strings(json["uri_prefixes"], "/uri_prefixes");
        var command = Strings(json["command"], "/command");
        try
        {
            return new StdioBackendRegistration(prefixes, command);
        }
        catch (ArgumentException ex)
        {
            throw new FormatException(ex.Message, ex);
        }
    }

    /// <summary>Starts the backend and checks <c>rpc.discover</c>. See <see cref="StdioCraftStore.StartAsync"/>.</summary>
    /// <inheritdoc/>
    public override async Task<ICraftStoreBackend> CreateBackendAsync(IConsumerStateStore? consumerState = null, CancellationToken cancellationToken = default) =>
        await StdioCraftStore.StartAsync(this, null, consumerState, cancellationToken).ConfigureAwait(false);

    private static string Text(JsonNode? node, string pointer) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : throw new FormatException($"{pointer} must be a string.");

    private static string[] Strings(JsonNode? node, string pointer) =>
        node is JsonArray array && array.Count > 0
            ? [.. array.Select((item, i) => Text(item, $"{pointer}/{i}"))]
            : throw new FormatException($"{pointer} must be a nonempty array of strings.");
}
