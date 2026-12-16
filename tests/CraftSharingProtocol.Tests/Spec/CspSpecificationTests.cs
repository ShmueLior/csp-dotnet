using System.Reflection;
using CraftSharingProtocol.Spec;

namespace CraftSharingProtocol.Tests.Spec;

public sealed class CspSpecificationTests
{
    [Fact]
    public void Version_MatchesTheVendoredSpec()
    {
        var vendored = File.ReadAllText(Path.Combine(Metadata("CspSpecDirectory"), "VERSION")).Trim();

        Assert.Equal(CspSpecification.Version, vendored);
    }

    [Fact]
    public void Version_MatchesTheBuildProperty()
    {
        Assert.Equal(CspSpecification.Version, Metadata("CraftSharingProtocolSpecVersion"));
    }

    [Fact]
    public void PackageVersion_IsOnTheSpecVersionLine()
    {
        var informational = typeof(CspSpecification).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion;

        Assert.StartsWith(CspSpecification.Version + "-", informational, StringComparison.Ordinal);
    }

    private static string Metadata(string key) =>
        typeof(CspSpecificationTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == key)
            .Value!;
}
