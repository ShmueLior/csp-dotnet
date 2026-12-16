namespace CraftSharingProtocol.Yaml;

/// <summary>
/// The parts of a <c>CRAFT.md</c> document, as returned by <see cref="Frontmatter.Split"/>.
/// </summary>
public sealed class FrontmatterSplit
{
    internal FrontmatterSplit(ReadOnlyMemory<byte> frontmatter, ReadOnlyMemory<byte> body)
    {
        Frontmatter = frontmatter;
        Body = body;
    }

    /// <summary>
    /// Gets the YAML bytes between the opening and closing <c>---</c> lines, without the delimiter lines.
    /// </summary>
    public ReadOnlyMemory<byte> Frontmatter { get; }

    /// <summary>
    /// Gets the exact bytes after the closing <c>---</c> line.
    /// </summary>
    public ReadOnlyMemory<byte> Body { get; }
}
