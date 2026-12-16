namespace CraftSharingProtocol.Model;

/// <summary>
/// Thrown when a CSP resource breaks one or more spec rules.
/// </summary>
public sealed class ResourceValidationException : Exception
{
    /// <summary>Creates the exception for <paramref name="errors"/>.</summary>
    /// <param name="resource">The resource kind, for example <c>craft index</c>.</param>
    /// <param name="errors">The violations; at least one.</param>
    public ResourceValidationException(string resource, IReadOnlyList<ValidationError> errors)
        : base(FormatMessage(resource, errors))
    {
        Errors = errors;
    }

    /// <summary>The violations, in document order.</summary>
    public IReadOnlyList<ValidationError> Errors { get; }

    private static string FormatMessage(string resource, IReadOnlyList<ValidationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return $"The {resource} is invalid: " + string.Join("; ", errors);
    }
}
