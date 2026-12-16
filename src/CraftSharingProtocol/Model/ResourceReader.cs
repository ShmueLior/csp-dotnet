using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Spec;

namespace CraftSharingProtocol.Model;

/// <summary>
/// Reads typed values from a JSON resource and collects every rule violation with its JSON Pointer.
/// </summary>
internal sealed class ResourceReader
{
    private static readonly string _specLine = CspSpecification.Version[..(CspSpecification.Version.LastIndexOf('.') + 1)];

    private readonly List<ValidationError> _errors = [];

    public IReadOnlyList<ValidationError> Errors => _errors;

    public bool IsValid => _errors.Count == 0;

    public static string Pointer(string parent, string token) =>
        parent + "/" + token.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    public void Fail(string rule, string pointer, string message) => _errors.Add(new ValidationError(rule, pointer, message));

    /// <summary>Reports every member of <paramref name="obj"/> that is not in <paramref name="allowed"/>.</summary>
    public void RejectUnknown(JsonObject obj, string pointer, string rule, params string[] allowed)
    {
        foreach (var (name, _) in obj)
        {
            if (Array.IndexOf(allowed, name) < 0)
            {
                Fail(rule, Pointer(pointer, name), $"Unknown member '{name}'.");
            }
        }
    }

    /// <summary>Gets a member; reports it when missing and <paramref name="required"/>.</summary>
    public bool TryGet(JsonObject obj, string name, string parent, string rule, bool required, out JsonNode? node, out string pointer)
    {
        pointer = Pointer(parent, name);
        if (obj.TryGetPropertyValue(name, out node))
        {
            return true;
        }

        if (required)
        {
            Fail(rule, pointer, $"'{name}' is required.");
        }

        return false;
    }

    public JsonObject? AsObject(JsonNode? node, string pointer, string rule)
    {
        if (node is JsonObject obj)
        {
            return obj;
        }

        Fail(rule, pointer, "Must be an object.");
        return null;
    }

    public JsonArray? AsArray(JsonNode? node, string pointer, string rule, int minItems = 0, int maxItems = int.MaxValue)
    {
        if (node is not JsonArray array)
        {
            Fail(rule, pointer, "Must be an array.");
            return null;
        }

        if (array.Count < minItems || array.Count > maxItems)
        {
            Fail(rule, pointer, maxItems == int.MaxValue
                ? $"Must have at least {minItems} item(s)."
                : $"Must have {minItems} to {maxItems} items.");
        }

        return array;
    }

    public string? AsString(JsonNode? node, string pointer, string rule)
    {
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.String)
        {
            return value.GetValue<string>();
        }

        Fail(rule, pointer, "Must be a string.");
        return null;
    }

    public bool? AsBoolean(JsonNode? node, string pointer, string rule)
    {
        var kind = node?.GetValueKind();
        if (kind is JsonValueKind.True or JsonValueKind.False)
        {
            return kind == JsonValueKind.True;
        }

        Fail(rule, pointer, "Must be a boolean.");
        return null;
    }

    public long? AsInteger(JsonNode? node, string pointer, string rule, long min, long max)
    {
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            && double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && double.IsFinite(number) && Math.Floor(number) == number)
        {
            if (number >= min && number <= max)
            {
                return (long)number;
            }

            Fail(rule, pointer, $"Must be an integer from {min} to {max}.");
            return null;
        }

        Fail(rule, pointer, "Must be an integer.");
        return null;
    }

    /// <summary>A finite JSON number of at least <paramref name="min"/>.</summary>
    public double? AsNumber(JsonNode? node, string pointer, string rule, double min)
    {
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            && double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && double.IsFinite(number))
        {
            if (number >= min)
            {
                return number;
            }

            Fail(rule, pointer, $"Must be at least {min.ToString(CultureInfo.InvariantCulture)}.");
            return null;
        }

        Fail(rule, pointer, "Must be a finite number.");
        return null;
    }

    /// <summary>A string member that passes <paramref name="check"/>.</summary>
    public string? GetString(JsonObject obj, string name, string parent, string rule, bool required = true, Func<string, bool>? check = null, string? expected = null)
    {
        if (!TryGet(obj, name, parent, rule, required, out var node, out var pointer))
        {
            return null;
        }

        return CheckString(AsString(node, pointer, rule), pointer, rule, check, expected);
    }

    public string? CheckString(string? value, string pointer, string rule, Func<string, bool>? check, string? expected)
    {
        if (value is not null && check is not null && !check(value))
        {
            Fail(rule, pointer, $"Must be {expected}.");
            return null;
        }

        return value;
    }

    /// <summary>The <c>csp_spec</c> gate: only the implemented spec minor is accepted.</summary>
    public string? GetSpecVersion(JsonObject obj)
    {
        var version = GetString(obj, "csp_spec", string.Empty, Rules.Conformance, check: s => s.Length > 0, expected: "a non-empty string");
        if (version is not null && !IsImplementedSpec(version))
        {
            Fail(Rules.Conformance, "/csp_spec", $"csp_spec '{version}' is not {_specLine}x; this library implements CSP {CspSpecification.Version}.");
            return null;
        }

        return version;
    }

    public CraftId? GetCraftId(JsonObject obj, string name, string parent, string rule, bool required = true) =>
        GetString(obj, name, parent, rule, required) is { } s ? Typed<CraftId>(s, CraftId.TryParse(s, out var id), id, Pointer(parent, name), Rules.LexicalRules, "a Craft ID (TypeID 'craft' with a UUIDv4 suffix)") : null;

    public Timestamp? GetTimestamp(JsonObject obj, string name, string parent, string rule, bool required = true) =>
        GetString(obj, name, parent, rule, required) is { } s ? Typed<Timestamp>(s, Timestamp.TryParse(s, out var t), t, Pointer(parent, name), Rules.LexicalRules, "a valid datetime such as 2026-09-21T13:07:00.000Z") : null;

    public RevisionDigest? GetDigest(JsonObject obj, string name, string parent, string rule, bool required = true) =>
        GetString(obj, name, parent, rule, required) is { } s ? Typed<RevisionDigest>(s, RevisionDigest.TryParse(s, out var d), d, Pointer(parent, name), rule, "'sha256:' followed by 64 lowercase hex digits") : null;

    public static string ItemPointer(string pointer, int index) => pointer + "/" + index.ToString(CultureInfo.InvariantCulture);

    public string? GetUserUri(JsonObject obj, string name, string parent, string rule, bool required = true) =>
        GetString(obj, name, parent, rule, required) is { } s ? CheckString(s, Pointer(parent, name), Rules.UserUri, Lexical.IsUserUri, "a UserUri such as example.com/alice") : null;

    public CraftUri? AsCraftUri(JsonNode? node, string pointer, string rule) =>
        AsString(node, pointer, rule) is { } s ? Typed<CraftUri>(s, CraftUri.TryParse(s, out var u), u, pointer, Rules.CraftUri, "a valid CraftUri") : null;

    /// <summary>A Unicode string of a bounded code point length.</summary>
    public string? GetText(JsonObject obj, string name, string parent, string rule, int min, int max, bool required = true) =>
        GetString(obj, name, parent, rule, required, s => Lexical.HasLength(s, min, max), $"a string of {min} to {max} characters");

    /// <summary>A Tag array with unique items (<c>tags.schema.json</c>).</summary>
    public IReadOnlyList<string>? GetTags(JsonObject obj, string name, string parent, bool required)
    {
        if (!TryGet(obj, name, parent, Rules.Tags, required, out var node, out var pointer))
        {
            return null;
        }

        return AsStringArray(node, pointer, Rules.Tags, 0, int.MaxValue, Lexical.IsTag, "a tag of 1 to 50 characters without surrounding white space or controls");
    }

    /// <summary>An array of unique strings, each passing <paramref name="check"/>.</summary>
    public IReadOnlyList<string>? AsStringArray(JsonNode? node, string pointer, string rule, int minItems, int maxItems, Func<string, bool> check, string expected)
    {
        if (AsArray(node, pointer, rule, minItems, maxItems) is not { } array)
        {
            return null;
        }

        var values = new List<string>(array.Count);
        var valid = true;
        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = pointer + "/" + i.ToString(CultureInfo.InvariantCulture);
            if (CheckString(AsString(array[i], itemPointer, rule), itemPointer, rule, check, expected) is { } value)
            {
                values.Add(value);
            }
            else
            {
                valid = false;
            }
        }

        if (valid && !Lexical.AreUnique(values))
        {
            Fail(rule, pointer, "Items must be unique.");
            valid = false;
        }

        return valid ? values : null;
    }

    private static bool IsImplementedSpec(string version)
    {
        if (!version.StartsWith(_specLine, StringComparison.Ordinal))
        {
            return false;
        }

        var patch = version.AsSpan(_specLine.Length);
        return !patch.IsEmpty && !patch.ContainsAnyExceptInRange('0', '9') && (patch.Length == 1 || patch[0] != '0');
    }

    private T? Typed<T>(string text, bool parsed, T value, string pointer, string rule, string expected)
        where T : struct
    {
        if (parsed)
        {
            return value;
        }

        Fail(rule, pointer, $"Must be {expected}, not '{text}'.");
        return null;
    }
}
