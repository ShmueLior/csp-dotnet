using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Integrity;

/// <summary>
/// The checks of data-model 7.2 "Digest and verification", in the order they run.
/// </summary>
public enum VerificationStep
{
    /// <summary>Step 1: manifest size, strict parse, shape, paths, total declared size and resource profile.</summary>
    Manifest = 1,

    /// <summary>Step 2: the manifest digest against the expected revision digest.</summary>
    Digest = 2,

    /// <summary>Step 3: the included file paths against the manifest; completeness of the file set.</summary>
    FileSet = 3,

    /// <summary>Step 4: each listed file's size limit, byte length, SHA-256 and executable state.</summary>
    FileIntegrity = 4,

    /// <summary>Step 5: the verified metadata and content under their resource and format rules.</summary>
    Content = 5,
}

/// <summary>
/// Thrown when a Craft revision fails verification. The whole revision is rejected: do not repair it or use a verified subset.
/// </summary>
public sealed class RevisionVerificationException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="step">The check that failed.</param>
    /// <param name="errors">The violations, at least one.</param>
    public RevisionVerificationException(VerificationStep step, IReadOnlyList<ValidationError> errors)
        : base(FormatMessage(step, errors))
    {
        Step = step;
        Errors = errors;
    }

    /// <summary>The check that failed. Later checks did not run.</summary>
    public VerificationStep Step { get; }

    /// <summary>The violations found by <see cref="Step"/>.</summary>
    public IReadOnlyList<ValidationError> Errors { get; }

    private static string FormatMessage(VerificationStep step, IReadOnlyList<ValidationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return $"Craft revision verification failed at step {(int)step} ({step}): " + string.Join("; ", errors);
    }
}
