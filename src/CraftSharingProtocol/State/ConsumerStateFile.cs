using System.Text.Json.Serialization;

namespace CraftSharingProtocol.State;

internal sealed class ConsumerStateFile
{
    public int Version { get; set; }

    public List<ConsumerStateRecord> Entries { get; set; } = [];
}

internal sealed class ConsumerStateRecord
{
    public string Store { get; set; } = string.Empty;

    /// <summary>"index" or "tombstone".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The accepted entry as canonical JSON text.</summary>
    public string Entry { get; set; } = string.Empty;
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConsumerStateFile))]
internal sealed partial class ConsumerStateJsonContext : JsonSerializerContext;
