using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace CraftSharingProtocol.Model;

/// <summary>
/// Request limits a backend advertises as <c>x-csp-limits</c> in its discovery document
/// (<c>common.schema.json#/$defs/DiscoveryLimits</c>).
/// </summary>
public sealed class DiscoveryLimits
{
    private const string Resource = "discovery limits";
    private const string Rule = "protocol.md#rpc-discover";
    private const long MaxSafeInteger = 9007199254740991;

    private DiscoveryLimits(long maxMessageBytes, long maxBatchItems)
    {
        MaxMessageBytes = maxMessageBytes;
        MaxBatchItems = maxBatchItems;
    }

    /// <summary>Largest accepted message in bytes, including the terminating newline on stdio.</summary>
    public long MaxMessageBytes { get; }

    /// <summary>Largest accepted number of requests in one batch.</summary>
    public long MaxBatchItems { get; }

    /// <summary>Validates discovery limits.</summary>
    /// <param name="json">The limits object.</param>
    /// <returns>The limits.</returns>
    /// <exception cref="ResourceValidationException">The object breaks a rule.</exception>
    public static DiscoveryLimits Parse(JsonObject json) => ResourceParser.Parse(json, Resource, Read);

    /// <summary>Tries to validate discovery limits.</summary>
    /// <param name="json">The limits object.</param>
    /// <param name="result">The limits, or <see langword="null"/> when invalid.</param>
    /// <param name="errors">The violations; empty when valid.</param>
    /// <returns><see langword="true"/> when the object is valid.</returns>
    public static bool TryParse(JsonObject json, [NotNullWhen(true)] out DiscoveryLimits? result, out IReadOnlyList<ValidationError> errors) =>
        ResourceParser.TryParse(json, Read, out result, out errors);

    private static DiscoveryLimits? Read(JsonObject json, ResourceReader reader)
    {
        reader.RejectUnknown(json, string.Empty, Rule, "max_message_bytes", "max_batch_items");
        var bytes = ReadLimit(json, "max_message_bytes", reader);
        var items = ReadLimit(json, "max_batch_items", reader);
        return reader.IsValid && bytes is { } b && items is { } i ? new DiscoveryLimits(b, i) : null;
    }

    private static long? ReadLimit(JsonObject json, string name, ResourceReader reader) =>
        reader.TryGet(json, name, string.Empty, Rule, required: true, out var node, out var pointer)
            ? reader.AsInteger(node, pointer, Rule, 1, MaxSafeInteger)
            : null;
}
