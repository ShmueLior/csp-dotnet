using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace CraftSharingProtocol.Yaml;

/// <summary>
/// Builds a <see cref="JsonObject"/> from the YamlDotNet event stream of one strict frontmatter mapping.
/// </summary>
internal sealed class FrontmatterReader
{
    internal const int MaxDepth = 64;
    internal const int MaxNodes = 16_384;

    private readonly Parser _parser;
    private int _nodes;

    private FrontmatterReader(string yaml)
    {
        _parser = new Parser(new StringReader(yaml));
    }

    public static JsonObject Read(string yaml) => new FrontmatterReader(yaml).ReadStream(yaml);

    // DocumentStart.Tags always holds the default '!' and '!!' handles, so a redundant '%TAG ! !'
    // is invisible in the event stream. Directives can only stand before an explicit '---', where
    // the only other lines are comments and blank lines, so any line there starting with '%' is one.
    private static void RejectDirectives(DocumentStart start, string yaml)
    {
        if (start.Version is not null)
        {
            throw new FormatException("YAML directives are not allowed in frontmatter.");
        }

        if (start.IsImplicit)
        {
            return;
        }

        var prefix = yaml.AsSpan(0, (int)start.End.Index);
        foreach (var line in prefix.EnumerateLines())
        {
            if (line.StartsWith("%", StringComparison.Ordinal))
            {
                throw new FormatException("YAML directives are not allowed in frontmatter.");
            }
        }
    }

    private JsonObject ReadStream(string yaml)
    {
        Expect<StreamStart>(Next());
        var e = Next();
        if (e is StreamEnd)
        {
            throw new FormatException("The frontmatter is empty; a mapping is required.");
        }

        Expect<DocumentStart>(e);
        RejectDirectives((DocumentStart)e, yaml);
        var root = ReadNode(Next(), 1) as JsonObject
            ?? throw new FormatException("The frontmatter root must be a mapping.");
        Expect<DocumentEnd>(Next());
        if (Next() is not StreamEnd)
        {
            throw new FormatException("The frontmatter must hold exactly one YAML document.");
        }

        return root;
    }

    private JsonNode? ReadNode(ParsingEvent e, int depth)
    {
        CheckNode(e, depth);
        switch (e)
        {
            case Scalar scalar:
                if (scalar.Style == ScalarStyle.Plain && CoreSchema.TryResolveNonString(scalar.Value, out var node))
                {
                    return node;
                }

                return JsonValue.Create(scalar.Value);

            case SequenceStart:
                var array = new JsonArray();
                for (var item = Next(); item is not SequenceEnd; item = Next())
                {
                    array.Add(ReadNode(item, depth + 1));
                }

                return array;

            case MappingStart:
                var mapping = new JsonObject();
                for (var key = Next(); key is not MappingEnd; key = Next())
                {
                    var name = ReadKey(key, depth + 1);
                    if (mapping.ContainsKey(name))
                    {
                        throw new FormatException($"Duplicate YAML key '{name}'.");
                    }

                    mapping.Add(name, ReadNode(Next(), depth + 1));
                }

                return mapping;

            default:
                throw new FormatException($"Unexpected YAML event {e.GetType().Name}.");
        }
    }

    private string ReadKey(ParsingEvent e, int depth)
    {
        CheckNode(e, depth);
        if (e is not Scalar scalar)
        {
            throw new FormatException("YAML mapping keys must be scalars.");
        }

        if (scalar.Style == ScalarStyle.Plain)
        {
            if (scalar.Value == "<<")
            {
                throw new FormatException("YAML merge keys are not allowed.");
            }

            if (CoreSchema.TryResolveNonString(scalar.Value, out _))
            {
                throw new FormatException($"YAML mapping key '{scalar.Value}' is not a string.");
            }
        }

        return scalar.Value;
    }

    private void CheckNode(ParsingEvent e, int depth)
    {
        if (e is AnchorAlias)
        {
            throw new FormatException("YAML aliases are not allowed.");
        }

        if (e is NodeEvent node)
        {
            if (!node.Anchor.IsEmpty)
            {
                throw new FormatException("YAML anchors are not allowed.");
            }

            if (!node.Tag.IsEmpty)
            {
                throw new FormatException("YAML tags are not allowed.");
            }
        }

        if (depth > MaxDepth)
        {
            throw new FormatException($"The frontmatter nests deeper than {MaxDepth} levels.");
        }

        if (++_nodes > MaxNodes)
        {
            throw new FormatException($"The frontmatter has more than {MaxNodes} nodes.");
        }
    }

    private ParsingEvent Next() =>
        _parser.MoveNext() ? _parser.Current! : throw new FormatException("Unexpected end of YAML.");

    private static void Expect<T>(ParsingEvent e)
        where T : ParsingEvent
    {
        if (e is not T)
        {
            throw new FormatException($"Unexpected YAML event {e.GetType().Name}.");
        }
    }
}
