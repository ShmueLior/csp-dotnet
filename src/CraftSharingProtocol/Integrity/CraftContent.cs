using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Integrity;

/// <summary>
/// Step 5 for <c>CRAFT.md</c>: frontmatter, the metadata subset of <see cref="CraftMetadata"/>, identity and body rules.
/// </summary>
internal static partial class CraftContent
{
    private const string MetadataRule = "data-model.md#craft-metadata";
    private const string PreferencesRule = "data-model.md#preferences";

    public static (CraftMetadata Metadata, string Body) Validate(ReadOnlyMemory<byte> document, CraftId? expectedCraftId)
    {
        FrontmatterSplit split;
        JsonObject mapping;
        try
        {
            split = Frontmatter.Split(document);
            mapping = Frontmatter.ParseMapping(split.Frontmatter.Span);
        }
        catch (FormatException ex)
        {
            throw Fail(new ValidationError(MetadataRule, string.Empty, ex.Message));
        }

        if (!CraftMetadata.TryParse(mapping, out var metadata, out var errors))
        {
            throw new RevisionVerificationException(VerificationStep.Content, errors);
        }

        if (expectedCraftId is { } expected && metadata.Id != expected)
        {
            throw Fail(new ValidationError(MetadataRule, "/id", $"The Craft ID '{metadata.Id}' is not the expected '{expected}'."));
        }

        // Frontmatter.Split has checked that the whole document is UTF-8.
        var body = Encoding.UTF8.GetString(split.Body.Span);

        // Every csp_pref token must name a declared preference. The CraftMetadata subset rejects
        // `preferences`, so no key is declared and any token is undeclared.
        if (PreferenceToken().Match(body) is { Success: true } token)
        {
            throw Fail(new ValidationError(PreferencesRule, string.Empty, $"The body references the undeclared preference '{token.Groups[1].Value}'."));
        }

        return (metadata, body);
    }

    private static RevisionVerificationException Fail(ValidationError error) => new(VerificationStep.Content, [error]);

    [GeneratedRegex(@"\{\{csp_pref\.([a-z][a-z0-9_]*)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PreferenceToken();
}
