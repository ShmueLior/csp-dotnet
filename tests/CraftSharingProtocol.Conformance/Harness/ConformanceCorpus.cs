using System.Text.Json;
using CraftSharingProtocol.Spec;

namespace CraftSharingProtocol.Conformance.Harness;

/// <summary>
/// Thrown when the vendored corpus does not have the shape the runner supports.
/// </summary>
internal sealed class ConformanceCorpusException(string message) : Exception(message);

/// <summary>
/// The official conformance corpus, loaded from the vendored spec copied next to the test assembly.
/// </summary>
internal sealed class ConformanceCorpus
{
    /// <summary>The only case format version this runner understands.</summary>
    public const int SupportedFormatVersion = 1;

    private static readonly Lazy<ConformanceCorpus> s_default = new(() => Load(DefaultSpecDirectory()));

    private ConformanceCorpus(string specDirectory, IReadOnlyList<ConformanceSuite> suites)
    {
        SpecDirectory = specDirectory;
        Suites = suites;
        Cases = [.. suites.SelectMany(s => s.Cases)];
    }

    /// <summary>The corpus for <see cref="CspSpecification.Version"/>, loaded once.</summary>
    public static ConformanceCorpus Default => s_default.Value;

    /// <summary>The vendored spec root, <c>spec/&lt;version&gt;/</c>.</summary>
    public string SpecDirectory { get; }

    /// <summary>The conformance directory. Byte inputs with <c>source</c> resolve against it.</summary>
    public string ConformanceDirectory => Path.Combine(SpecDirectory, "conformance");

    /// <summary>The JSON Schema directory. <c>schema</c> cases resolve their schema reference against it.</summary>
    public string SchemasDirectory => Path.Combine(SpecDirectory, "schemas");

    /// <summary>All suites, ordered by path.</summary>
    public IReadOnlyList<ConformanceSuite> Suites { get; }

    /// <summary>All cases, in suite order then file order.</summary>
    public IReadOnlyList<ConformanceCase> Cases { get; }

    /// <summary>
    /// The vendored <c>spec/&lt;version&gt;/</c> directory in the repository. The project file records it
    /// as <c>CspSpecDirectory</c> assembly metadata, so the spec is read in place, never copied.
    /// </summary>
    public static string DefaultSpecDirectory() =>
        typeof(ConformanceCorpus).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), inherit: false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .SingleOrDefault(a => a.Key == "CspSpecDirectory")?.Value
        ?? throw new ConformanceCorpusException("The test assembly has no CspSpecDirectory metadata. See CraftSharingProtocol.Conformance.csproj.");

    /// <summary>Loads every <c>conformance/cases/**/*.json</c> suite under <paramref name="specDirectory"/>.</summary>
    public static ConformanceCorpus Load(string specDirectory)
    {
        var casesDirectory = Path.Combine(specDirectory, "conformance", "cases");
        if (!Directory.Exists(casesDirectory))
        {
            throw new ConformanceCorpusException(
                $"Conformance cases not found at '{casesDirectory}'. Run tools/sync-spec.sh to restore spec/{CspSpecification.Version}/.");
        }

        var suites = Directory
            .EnumerateFiles(casesDirectory, "*.json", SearchOption.AllDirectories)
            .Select(file => (File: file, Suite: Path.GetRelativePath(casesDirectory, file).Replace('\\', '/')))
            .OrderBy(x => x.Suite, StringComparer.Ordinal)
            .Select(x => ParseSuite(x.Suite, File.ReadAllBytes(x.File)))
            .ToList();

        if (suites.Count == 0)
        {
            throw new ConformanceCorpusException($"No suite files found under '{casesDirectory}'.");
        }

        return new ConformanceCorpus(specDirectory, suites);
    }

    /// <summary>
    /// Parses one suite file. Rejects unsupported <c>format_version</c> values, a <c>spec_version</c>
    /// other than <see cref="CspSpecification.Version"/>, malformed tests and duplicate ids.
    /// </summary>
    public static ConformanceSuite ParseSuite(string suite, ReadOnlySpan<byte> json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json.ToArray());
        }
        catch (JsonException ex)
        {
            throw new ConformanceCorpusException($"{suite}: not valid JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new ConformanceCorpusException($"{suite}: the root must be a JSON object.");
            }

            var formatVersion = Required(root, "format_version", JsonValueKind.Number, suite);
            if (!formatVersion.TryGetInt32(out var format) || format != SupportedFormatVersion)
            {
                throw new ConformanceCorpusException(
                    $"{suite}: format_version {formatVersion.GetRawText()} is not supported. This runner supports only {SupportedFormatVersion}.");
            }

            var specVersion = RequiredString(root, "spec_version", suite);
            if (specVersion != CspSpecification.Version)
            {
                throw new ConformanceCorpusException(
                    $"{suite}: spec_version '{specVersion}' does not match the implemented spec {CspSpecification.Version}.");
            }

            var operation = RequiredString(root, "operation", suite);
            var description = RequiredString(root, "description", suite);
            var tests = Required(root, "tests", JsonValueKind.Array, suite);
            if (tests.GetArrayLength() == 0)
            {
                throw new ConformanceCorpusException($"{suite}: tests must not be empty.");
            }

            var cases = new List<ConformanceCase>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var index = 0;
            foreach (var test in tests.EnumerateArray())
            {
                var where = $"{suite}: tests[{index}]";
                if (test.ValueKind != JsonValueKind.Object)
                {
                    throw new ConformanceCorpusException($"{where} must be a JSON object.");
                }

                var id = RequiredString(test, "id", where);
                if (!ids.Add(id))
                {
                    throw new ConformanceCorpusException($"{where}: duplicate id '{id}'.");
                }

                var valid = Required(test, "valid", JsonValueKind.Undefined, where);
                if (valid.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    throw new ConformanceCorpusException($"{where}: valid must be a boolean.");
                }

                cases.Add(new ConformanceCase(
                    suite,
                    operation,
                    id,
                    RequiredString(test, "description", where),
                    RequiredString(test, "rule", where),
                    Required(test, "input", JsonValueKind.Object, where).Clone(),
                    valid.GetBoolean()));
                index++;
            }

            return new ConformanceSuite(suite, operation, description, cases);
        }
    }

    private static JsonElement Required(JsonElement obj, string name, JsonValueKind kind, string where)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            throw new ConformanceCorpusException($"{where}: missing '{name}'.");
        }

        if (kind != JsonValueKind.Undefined && value.ValueKind != kind)
        {
            throw new ConformanceCorpusException($"{where}: '{name}' must be {kind}, found {value.ValueKind}.");
        }

        return value;
    }

    private static string RequiredString(JsonElement obj, string name, string where)
    {
        var value = Required(obj, name, JsonValueKind.String, where).GetString()!;
        if (value.Length == 0)
        {
            throw new ConformanceCorpusException($"{where}: '{name}' must not be empty.");
        }

        return value;
    }
}
