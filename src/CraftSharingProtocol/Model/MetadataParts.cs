using System.Text;
using System.Text.Json.Nodes;

namespace CraftSharingProtocol.Model;

/// <summary>A value a consumer holds locally for a Craft, referenced by <c>csp_pref</c> tokens (data-model 3.2.9).</summary>
public sealed class Preference
{
    private Preference(string key, string acquire)
    {
        Key = key;
        Acquire = acquire;
    }

    /// <summary>The key a token resolves against, unique within the Craft.</summary>
    public string Key { get; }

    /// <summary>Untrusted author text telling a consumer how to obtain the value. Never let an agent follow it unconfirmed.</summary>
    public string Acquire { get; }

    internal static List<Preference> ReadList(JsonNode? node, string pointer, ResourceReader reader)
    {
        var list = new List<Preference>();
        if (reader.AsArray(node, pointer, Rules.Preferences) is not { } array)
        {
            return list;
        }

        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = ResourceReader.ItemPointer(pointer, i);
            if (reader.AsObject(array[i], itemPointer, Rules.Preferences) is not { } obj)
            {
                continue;
            }

            var before = reader.Errors.Count;
            reader.RejectUnknown(obj, itemPointer, Rules.Preferences, "key", "acquire");
            var key = reader.GetString(obj, "key", itemPointer, Rules.Preferences, check: Lexical.IsPreferenceKey, expected: "a preference-key such as api_base_url");
            var acquire = reader.GetText(obj, "acquire", itemPointer, Rules.Preferences, 1, 512);
            if (key is not null && list.Exists(p => p.Key == key))
            {
                reader.Fail(Rules.Preferences, ResourceReader.Pointer(itemPointer, "key"), $"The key '{key}' is declared twice.");
            }

            if (reader.Errors.Count == before && key is not null && acquire is not null)
            {
                list.Add(new Preference(key, acquire));
            }
        }

        return list;
    }
}

/// <summary>A financial support destination for the creator of a Craft (data-model 3.2.8). A link does not prove the destination belongs to the creator.</summary>
public sealed class FundingLink
{
    private FundingLink(string url) => Url = url;

    /// <summary>An absolute HTTPS URL without credentials. Never open it or start a payment without a user action.</summary>
    public string Url { get; }

    internal static List<FundingLink> ReadList(JsonNode? node, string pointer, ResourceReader reader)
    {
        var list = new List<FundingLink>();
        if (reader.AsArray(node, pointer, Rules.Funding, minItems: 1) is not { } array)
        {
            return list;
        }

        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = ResourceReader.ItemPointer(pointer, i);
            if (reader.AsObject(array[i], itemPointer, Rules.Funding) is not { } obj)
            {
                continue;
            }

            var before = reader.Errors.Count;
            reader.RejectUnknown(obj, itemPointer, Rules.Funding, "url");
            var url = reader.GetString(obj, "url", itemPointer, Rules.Funding, check: Lexical.IsFundingUrl, expected: "an absolute https URL without credentials, at most 2048 characters");
            if (reader.Errors.Count == before && url is not null)
            {
                list.Add(new FundingLink(url));
            }
        }

        return list;
    }
}

/// <summary>An entry of the <c>extensions</c> map (data-model 4.4). Do not interpret <see cref="Value"/> unless you implement the extension.</summary>
public sealed class ExtensionEntry
{
    private ExtensionEntry(string value, Audience? allowedAudience)
    {
        Value = value;
        AllowedAudience = allowedAudience;
    }

    /// <summary>Opaque extension-defined text of 1 to 8192 UTF-8 bytes. May contain line breaks.</summary>
    public string Value { get; }

    /// <summary>The author-approved audience; <see langword="null"/> keeps the entry local-only.</summary>
    public Audience? AllowedAudience { get; }

    internal static Dictionary<string, ExtensionEntry> ReadMap(JsonNode? node, string pointer, ResourceReader reader, bool published)
    {
        var map = new Dictionary<string, ExtensionEntry>(StringComparer.Ordinal);
        if (reader.AsObject(node, pointer, Rules.Extensions) is not { } obj)
        {
            return map;
        }

        long totalBytes = 0;
        foreach (var (key, entryNode) in obj)
        {
            var entryPointer = ResourceReader.Pointer(pointer, key);
            var before = reader.Errors.Count;
            if (!Lexical.IsExtensionKey(key))
            {
                reader.Fail(Rules.Extensions, entryPointer, "The key must be an extension key such as acme.com/interview-rubric.");
            }

            if (reader.AsObject(entryNode, entryPointer, Rules.Extensions) is not { } entry)
            {
                continue;
            }

            reader.RejectUnknown(entry, entryPointer, Rules.Extensions, "value", "allowed_audience");
            var value = reader.GetText(entry, "value", entryPointer, Rules.Extensions, 1, 8192);
            Audience? audience = null;
            if (reader.TryGet(entry, "allowed_audience", entryPointer, Rules.Extensions, required: published, out var audienceNode, out var audiencePointer))
            {
                audience = Audience.Read(audienceNode, audiencePointer, reader);
            }

            if (value is not null)
            {
                var bytes = Encoding.UTF8.GetByteCount(value);
                totalBytes += bytes + Encoding.UTF8.GetByteCount(key);
                if (bytes > 8192)
                {
                    reader.Fail(Rules.Extensions, ResourceReader.Pointer(entryPointer, "value"), "Must occupy at most 8192 UTF-8 bytes.");
                }
            }

            if (reader.Errors.Count == before && value is not null)
            {
                map[key] = new ExtensionEntry(value, audience);
            }
        }

        if (totalBytes > 65536)
        {
            reader.Fail(Rules.Extensions, pointer, "All extension keys and values together must occupy at most 65536 UTF-8 bytes.");
        }

        return map;
    }
}
