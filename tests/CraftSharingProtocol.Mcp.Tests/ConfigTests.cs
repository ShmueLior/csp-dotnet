using CraftSharingProtocol.Mcp.Config;

namespace CraftSharingProtocol.Mcp.Tests;

public sealed class ConfigTests
{
    [Fact]
    public void Parse_ValidConfig_NormalizesStores()
    {
        var statePath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "state"));
        var json = System.Text.Json.JsonSerializer.Serialize(new { stores = new[] { "csp+file:/srv/a", "CSP+FILE://localhost/srv/b" }, statePath });
        var config = McpConfig.Parse(json, "c.json");
        Assert.Equal(["csp+file:///srv/a", "csp+file:///srv/b"], config.Stores.Select(s => s.Value));
        Assert.Equal(statePath, config.StatePath);
        Assert.True(config.Contains(FakeBackend.Store("a")));
    }

    [Theory]
    [InlineData("[]", "must be a JSON object")]
    [InlineData("{", "not valid JSON")]
    [InlineData("{}", "Missing required field 'stores'")]
    [InlineData("{\"stores\":[]}", "at least one store")]
    [InlineData("{\"stores\":\"x\"}", "must be an array")]
    [InlineData("{\"stores\":[1]}", "stores[0] must be a string")]
    [InlineData("{\"stores\":[\"http://x\"]}", "not a valid StoreUri")]
    [InlineData("{\"stores\":[\"csp+file:///a/../b\"]}", "not a valid StoreUri")]
    [InlineData("{\"stores\":[\"csp+https://example.com/s\"]}", "Only csp+file")]
    [InlineData("{\"stores\":[\"csp+file:///a\",\"csp+file://localhost/a\"]}", "duplicates")]
    [InlineData("{\"stores\":[\"csp+file:///a\"],\"extra\":1}", "Unknown field 'extra'")]
    [InlineData("{\"stores\":[\"csp+file:///a\"],\"Stores\":[]}", "Unknown field 'Stores'")]
    [InlineData("{\"stores\":[\"csp+file:///a\"],\"stores\":[\"csp+file:///b\"]}", "Duplicate field 'stores'")]
    [InlineData("{\"stores\":[\"csp+file:///a\"],\"statePath\":\"rel\"}", "absolute path")]
    [InlineData("{\"stores\":[\"csp+file:///a\"],\"statePath\":3}", "non-empty string")]
    [InlineData("{\"stores\":[\"csp+file:///a\"],}", "not valid JSON")]
    public void Parse_Invalid_ReportsClearError(string json, string expected)
    {
        var e = Assert.Throws<ConfigException>(() => McpConfig.Parse(json, "c.json"));
        Assert.Contains(expected, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("csp+file:///C:/stores/a", "csp+file:///C%3A/stores/a")]
    [InlineData("csp+file:/d:/x", "csp+file:///d%3A/x")]
    [InlineData("CSP+FILE://localhost/E:/x/y", "csp+file:///E%3A/x/y")]
    public void Parse_WindowsDriveColon_NormalizesToPercentEncoding(string store, string expected)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { stores = new[] { store } });
        var config = McpConfig.Parse(json, "c.json");
        Assert.Equal(expected, Assert.Single(config.Stores).Value);
    }

    [Fact]
    public void Parse_CollectsEveryProblem()
    {
        var e = Assert.Throws<ConfigException>(() => McpConfig.Parse("{\"stores\":[\"nope\",\"nope2\"],\"x\":1}", "c.json"));
        Assert.Equal(3, e.Errors.Count);
    }

    [Fact]
    public void Load_MissingFile_Throws()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "config.json");
        var e = Assert.Throws<ConfigException>(() => McpConfig.Load(path));
        Assert.Contains("Cannot read config file", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolvePath_PrefersOptionThenEnvironmentThenDefault()
    {
        var previous = Environment.GetEnvironmentVariable(McpConfig.EnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(McpConfig.EnvironmentVariable, null);
            Assert.Equal("opt.json", McpConfig.ResolvePath("opt.json"));
            Assert.Equal(McpConfig.DefaultPath(), McpConfig.ResolvePath(null));
            Assert.Contains("csp-dotnet", McpConfig.DefaultPath(), StringComparison.Ordinal);
            Environment.SetEnvironmentVariable(McpConfig.EnvironmentVariable, "env.json");
            Assert.Equal("env.json", McpConfig.ResolvePath(null));
            Assert.Equal("opt.json", McpConfig.ResolvePath("opt.json"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(McpConfig.EnvironmentVariable, previous);
        }
    }
}
