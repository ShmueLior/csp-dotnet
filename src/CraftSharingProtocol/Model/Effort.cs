using System.Globalization;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Model;

/// <summary>
/// Cumulative resources spent developing and validating a Craft revision (data-model 3.2.6). Absent values mean
/// unknown, not zero. Effort is not billing data, proof of quality or realized savings.
/// </summary>
public sealed class CraftEffort
{
    private CraftEffort(double? modelCostUsd, double? agentDurationMinutes, long? humanTurnCount, ModelIdentity? model, IReadOnlyList<ModelUsage> modelUsages, IReadOnlyList<EffortSource>? sources)
    {
        ModelCostUsd = modelCostUsd;
        AgentDurationMinutes = agentDurationMinutes;
        HumanTurnCount = humanTurnCount;
        Model = model;
        ModelUsages = modelUsages;
        Sources = sources;
    }

    /// <summary>Estimated USD cost of recorded model usage, or <see langword="null"/> when unknown.</summary>
    public double? ModelCostUsd { get; }

    /// <summary>Sum of recorded agent turn durations in minutes, or <see langword="null"/> when unknown.</summary>
    public double? AgentDurationMinutes { get; }

    /// <summary>Human turns across the contributing sessions, or <see langword="null"/> when unknown.</summary>
    public long? HumanTurnCount { get; }

    /// <summary>The observed model of the primary agent, or <see langword="null"/> when unknown.</summary>
    public ModelIdentity? Model { get; }

    /// <summary>Usage per model. Empty when absent.</summary>
    public IReadOnlyList<ModelUsage> ModelUsages { get; }

    /// <summary>Contributing agent sessions. Local-only: <see langword="null"/> when absent, and never present in published metadata.</summary>
    public IReadOnlyList<EffortSource>? Sources { get; }

    internal static CraftEffort? Read(JsonNode? node, string pointer, ResourceReader reader, bool published)
    {
        const string Rule = Rules.Effort;
        if (reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        reader.RejectUnknown(obj, pointer, Rule, "model_cost_usd", "agent_duration_minutes", "human_turn_count", "model", "model_usage", "sources");
        var cost = ReadNumber(obj, "model_cost_usd", pointer, reader);
        var minutes = ReadNumber(obj, "agent_duration_minutes", pointer, reader);
        var turns = ReadInteger(obj, "human_turn_count", pointer, reader);
        ModelIdentity? model = null;
        if (reader.TryGet(obj, "model", pointer, Rule, required: false, out var modelNode, out var modelPointer))
        {
            model = ModelIdentity.Read(modelNode, modelPointer, reader);
        }

        var usage = new List<ModelUsage>();
        if (reader.TryGet(obj, "model_usage", pointer, Rule, required: false, out var usageNode, out var usagePointer)
            && reader.AsArray(usageNode, usagePointer, Rule) is { } usageArray)
        {
            for (var i = 0; i < usageArray.Count; i++)
            {
                if (ModelUsage.Read(usageArray[i], ResourceReader.ItemPointer(usagePointer, i), reader) is { } item)
                {
                    usage.Add(item);
                }
            }
        }

        List<EffortSource>? sources = null;
        if (reader.TryGet(obj, "sources", pointer, Rule, required: false, out var sourcesNode, out var sourcesPointer))
        {
            if (published)
            {
                reader.Fail(Rules.Publication, sourcesPointer, "Local-only 'sources' must not be published.");
            }
            else if (reader.AsArray(sourcesNode, sourcesPointer, Rule) is { } sourcesArray)
            {
                sources = [];
                for (var i = 0; i < sourcesArray.Count; i++)
                {
                    if (EffortSource.Read(sourcesArray[i], ResourceReader.ItemPointer(sourcesPointer, i), reader) is { } item)
                    {
                        sources.Add(item);
                    }
                }
            }
        }

        return reader.Errors.Count == before ? new CraftEffort(cost, minutes, turns, model, usage, sources) : null;
    }

    internal static double? ReadNumber(JsonObject obj, string name, string parent, ResourceReader reader) =>
        reader.TryGet(obj, name, parent, Rules.Effort, required: false, out var node, out var pointer) ? reader.AsNumber(node, pointer, Rules.Effort, 0) : null;

    internal static long? ReadInteger(JsonObject obj, string name, string parent, ResourceReader reader) =>
        reader.TryGet(obj, name, parent, Rules.Effort, required: false, out var node, out var pointer) ? reader.AsInteger(node, pointer, Rules.Effort, 0, 9007199254740991) : null;
}

/// <summary>The observed identity of a model (<c>craft_metadata.schema.json#/$defs/ModelIdentity</c>).</summary>
public sealed class ModelIdentity
{
    private ModelIdentity(string name) => Name = name;

    /// <summary>The model name, preserved as recorded.</summary>
    public string Name { get; }

    internal static ModelIdentity? Read(JsonNode? node, string pointer, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, Rules.Effort) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        reader.RejectUnknown(obj, pointer, Rules.Effort, "name");
        var name = reader.GetString(obj, "name", pointer, Rules.Effort, check: Lexical.HasNonWhiteSpace, expected: "a name with a non-white-space character");
        return reader.Errors.Count == before && name is not null ? new ModelIdentity(name) : null;
    }
}

/// <summary>Usage attributed to one model (<c>craft_metadata.schema.json#/$defs/ModelUsage</c>). Absent counts are unknown, not zero.</summary>
public sealed class ModelUsage
{
    private ModelUsage(ModelIdentity model, long?[] counts, double? costUsd)
    {
        Model = model;
        InputTokens = counts[0];
        OutputTokens = counts[1];
        CacheReadTokens = counts[2];
        CacheWriteTokens = counts[3];
        ToolCallCount = counts[4];
        ModelResponseCount = counts[5];
        ModelCostUsd = costUsd;
    }

    /// <summary>The model the usage is attributed to.</summary>
    public ModelIdentity Model { get; }

    /// <summary>Total input tokens, including cache-read and cache-write tokens. Do not add those to it.</summary>
    public long? InputTokens { get; }

    /// <summary>Output tokens produced by this model.</summary>
    public long? OutputTokens { get; }

    /// <summary>Input tokens served from cache, included in <see cref="InputTokens"/> when that total is known.</summary>
    public long? CacheReadTokens { get; }

    /// <summary>Input tokens reported as cache writes, included in <see cref="InputTokens"/> when that total is known.</summary>
    public long? CacheWriteTokens { get; }

    /// <summary>Tool calls this model made.</summary>
    public long? ToolCallCount { get; }

    /// <summary>Distinct responses generated by this model.</summary>
    public long? ModelResponseCount { get; }

    /// <summary>Estimated USD cost of this model's recorded usage.</summary>
    public double? ModelCostUsd { get; }

    internal static ModelUsage? Read(JsonNode? node, string pointer, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, Rules.Effort) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        string[] counters = ["input_tokens", "output_tokens", "cache_read_tokens", "cache_write_tokens", "tool_call_count", "model_response_count"];
        reader.RejectUnknown(obj, pointer, Rules.Effort, [.. counters, "model", "model_cost_usd"]);
        ModelIdentity? model = null;
        if (reader.TryGet(obj, "model", pointer, Rules.Effort, required: true, out var modelNode, out var modelPointer))
        {
            model = ModelIdentity.Read(modelNode, modelPointer, reader);
        }

        var counts = counters.Select(name => CraftEffort.ReadInteger(obj, name, pointer, reader)).ToArray();
        var cost = CraftEffort.ReadNumber(obj, "model_cost_usd", pointer, reader);
        return reader.Errors.Count == before && model is not null ? new ModelUsage(model, counts, cost) : null;
    }
}

/// <summary>A contributing agent session and its measurement window (<c>craft_metadata.schema.json#/$defs/EffortSource</c>). Local-only.</summary>
public sealed class EffortSource
{
    private EffortSource(string reference, Timestamp? windowStart, Timestamp? windowEnd)
    {
        Reference = reference;
        WindowStart = windowStart;
        WindowEnd = windowEnd;
    }

    /// <summary>An absolute URI identifying the session or its stored transcript.</summary>
    public string Reference { get; }

    /// <summary>Start of the measured session window, if known.</summary>
    public Timestamp? WindowStart { get; }

    /// <summary>End of the measured session window, if known.</summary>
    public Timestamp? WindowEnd { get; }

    internal static EffortSource? Read(JsonNode? node, string pointer, ResourceReader reader)
    {
        const string Rule = Rules.Effort;
        if (reader.AsObject(node, pointer, Rule) is not { } obj)
        {
            return null;
        }

        var before = reader.Errors.Count;
        reader.RejectUnknown(obj, pointer, Rule, "reference", "window_start", "window_end");
        var reference = reader.GetString(obj, "reference", pointer, Rule, check: Lexical.IsAbsoluteUrl, expected: "an absolute URI");
        var start = reader.GetTimestamp(obj, "window_start", pointer, Rule, required: false);
        var end = reader.GetTimestamp(obj, "window_end", pointer, Rule, required: false);
        if (start is { } s && end is { } e && e.Instant < s.Instant)
        {
            reader.Fail(Rule, ResourceReader.Pointer(pointer, "window_end"), "'window_end' must not precede 'window_start'.");
        }

        return reader.Errors.Count == before && reference is not null ? new EffortSource(reference, start, end) : null;
    }
}
