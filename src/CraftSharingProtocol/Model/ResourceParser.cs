using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace CraftSharingProtocol.Model;

/// <summary>Shared Parse and TryParse plumbing for the resource models.</summary>
internal static class ResourceParser
{
    public static T Parse<T>(JsonObject json, string resource, Func<JsonObject, ResourceReader, T?> read)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(json);
        return TryParse(json, read, out var result, out var errors) ? result : throw new ResourceValidationException(resource, errors);
    }

    public static bool TryParse<T>(JsonObject json, Func<JsonObject, ResourceReader, T?> read, [NotNullWhen(true)] out T? result, out IReadOnlyList<ValidationError> errors)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(json);
        var reader = new ResourceReader();

        // Validate and keep a private copy so later changes to the caller's object cannot bypass validation.
        var value = read((JsonObject)json.DeepClone(), reader);
        errors = reader.Errors;
        if (reader.IsValid && value is not null)
        {
            result = value;
            return true;
        }

        result = null;
        return false;
    }
}
