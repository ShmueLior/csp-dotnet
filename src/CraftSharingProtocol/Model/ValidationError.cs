namespace CraftSharingProtocol.Model;

/// <summary>
/// One rule violation found while validating a CSP resource (data-model 10).
/// </summary>
/// <param name="Rule">The spec rule reference, for example <c>data-model.md#craft-index</c>.</param>
/// <param name="JsonPointer">The RFC 6901 JSON Pointer of the offending value; empty for the whole resource.</param>
/// <param name="Message">A short description of the violation.</param>
public sealed record ValidationError(string Rule, string JsonPointer, string Message)
{
    /// <summary>Returns <c>rule at pointer: message</c>.</summary>
    /// <returns>The formatted error.</returns>
    public override string ToString() => $"{Rule} at '{JsonPointer}': {Message}";
}
