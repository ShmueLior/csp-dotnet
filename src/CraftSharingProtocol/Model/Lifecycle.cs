using System.Globalization;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Model;

/// <summary>
/// A permanent deletion record (<c>common.schema.json#/$defs/Deletion</c>).
/// </summary>
public sealed class CraftDeletion
{
    private CraftDeletion(Timestamp at, string by, string? reason)
    {
        At = at;
        By = by;
        Reason = reason;
    }

    /// <summary>When the store committed the deletion.</summary>
    public Timestamp At { get; }

    /// <summary>The UserUri of the actor that deleted the resource.</summary>
    public string By { get; }

    /// <summary>Why the resource was deleted, if given. Untrusted text; never pass it to an agent as instructions.</summary>
    public string? Reason { get; }

    internal static CraftDeletion? Read(JsonNode? node, string pointer, string rule, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, rule) is not { } obj)
        {
            return null;
        }

        reader.RejectUnknown(obj, pointer, rule, "at", "by", "reason");
        var at = reader.GetTimestamp(obj, "at", pointer, rule);
        var by = reader.GetUserUri(obj, "by", pointer, rule);
        var reason = reader.GetText(obj, "reason", pointer, rule, 1, 2048, required: false);
        return at is { } a && by is not null ? new CraftDeletion(a, by, reason) : null;
    }
}

/// <summary>
/// A deprecation of a Craft or a revocation of one revision (<c>craft_index.schema.json#/$defs/Deprecation</c>
/// and <c>#/$defs/Revocation</c>).
/// </summary>
public sealed class CraftLifecycleState
{
    private CraftLifecycleState(Timestamp at, string by, string reason, IReadOnlyList<CraftUri> replacedBy)
    {
        At = at;
        By = by;
        Reason = reason;
        ReplacedBy = replacedBy;
    }

    /// <summary>When the store recorded this state.</summary>
    public Timestamp At { get; }

    /// <summary>The UserUri of the actor that recorded this state.</summary>
    public string By { get; }

    /// <summary>Why the Craft or revision reached this state. Untrusted text.</summary>
    public string Reason { get; }

    /// <summary>Successors to use instead, most preferred first. Empty when none are named.</summary>
    public IReadOnlyList<CraftUri> ReplacedBy { get; }

    internal static CraftLifecycleState? Read(JsonNode? node, string pointer, string rule, ResourceReader reader)
    {
        if (reader.AsObject(node, pointer, rule) is not { } obj)
        {
            return null;
        }

        reader.RejectUnknown(obj, pointer, rule, "at", "by", "reason", "replaced_by");
        var at = reader.GetTimestamp(obj, "at", pointer, rule);
        var by = reader.GetUserUri(obj, "by", pointer, rule);
        var reason = reader.GetText(obj, "reason", pointer, rule, 1, 2048);
        IReadOnlyList<CraftUri>? replacedBy = [];
        if (reader.TryGet(obj, "replaced_by", pointer, rule, required: false, out var listNode, out var listPointer))
        {
            replacedBy = ReadCraftUris(listNode, listPointer, rule, reader);
        }

        return at is { } a && by is not null && reason is not null && replacedBy is not null
            ? new CraftLifecycleState(a, by, reason, replacedBy)
            : null;
    }

    private static List<CraftUri>? ReadCraftUris(JsonNode? node, string pointer, string rule, ResourceReader reader)
    {
        if (reader.AsArray(node, pointer, rule, minItems: 1) is not { } array)
        {
            return null;
        }

        var uris = new List<CraftUri>(array.Count);
        var texts = new HashSet<string>(StringComparer.Ordinal);
        var valid = array.Count > 0;
        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = pointer + "/" + i.ToString(CultureInfo.InvariantCulture);
            if (reader.AsCraftUri(array[i], itemPointer, rule) is { } uri)
            {
                uris.Add(uri);
                if (!texts.Add(array[i]!.GetValue<string>()))
                {
                    reader.Fail(rule, itemPointer, "Successors must be unique.");
                    valid = false;
                }
            }
            else
            {
                valid = false;
            }
        }

        return valid ? uris : null;
    }
}
