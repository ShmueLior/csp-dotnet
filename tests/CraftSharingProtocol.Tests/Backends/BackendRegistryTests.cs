using System.Text.Json.Nodes;
using CraftSharingProtocol.Backends;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Tests.FileStore;

namespace CraftSharingProtocol.Tests.Backends;

public sealed class BackendRegistryTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("csp+file:///srv/crafts/", "csp+file:///srv/crafts", true)]
    [InlineData("csp+file:///srv/crafts/", "csp+file:///srv/crafts/team", true)]
    [InlineData("csp+file:///srv/crafts/", "csp+file:///srv/crafts-other", false)]
    [InlineData("csp+file:///srv/crafts/", "csp+file:///srv", false)]
    [InlineData("csp+file:///", "csp+file:///srv/crafts", true)]
    [InlineData("csp+file://", "csp+file:///srv/crafts", true)]
    [InlineData("csp+file://", "csp+file://nas/crafts", false)]
    [InlineData("csp+file://nas/", "csp+file://nas/crafts", true)]
    [InlineData("csp+https://github.com/", "csp+https://github.com/alice/crafts", true)]
    [InlineData("csp+https://github.com/", "csp+https://github.company.com/crafts", false)]
    [InlineData("csp+https://github.com/alice/", "csp+https://github.com/Alice/crafts", false)]
    [InlineData("csp+https://", "csp+https://example.com/crafts", true)]
    [InlineData("csp+https://", "csp+https://127.0.0.1/crafts", false)]
    [InlineData("csp+https://", "csp+https://localhost/crafts", false)]
    [InlineData("csp+https://", "csp+file:///srv/crafts", false)]
    public void Covers_MatchesAtPathBoundaries(string prefix, string store, bool covered)
    {
        var registration = new StdioBackendRegistration([prefix], ["backend"]);

        Assert.Equal(covered, registration.Covers(StoreUri.Parse(store)));
    }

    [Theory]
    [InlineData("csp+file:///srv/crafts")]
    [InlineData("CSP+file:///srv/")]
    [InlineData("csp+file:///srv/../x/")]
    [InlineData("csp+https://GitHub.com/")]
    [InlineData("https://github.com/")]
    [InlineData("csp+https://github.com/?q/")]
    [InlineData("")]
    public void Prefix_MustBeNormalizedAndEndInSlash(string prefix)
    {
        Assert.Throws<ArgumentException>(() => new StdioBackendRegistration([prefix], ["backend"]));
    }

    [Theory]
    [InlineData("csp+file:///srv/", "csp+file:///srv/crafts/", true)]
    [InlineData("csp+file://", "csp+file:///srv/crafts/", true)]
    [InlineData("csp+file:///srv/crafts/", "csp+file:///srv/crafts-other/", false)]
    [InlineData("csp+https://github.com/", "csp+file:///srv/", false)]
    public void Registry_RejectsOverlappingScopes(string a, string b, bool overlaps)
    {
        BackendRegistration[] registrations =
        [
            new StdioBackendRegistration([a], ["one"]),
            new StdioBackendRegistration([b], ["two"]),
        ];

        if (overlaps)
        {
            Assert.Throws<ArgumentException>(() => new BackendRegistry(registrations));
        }
        else
        {
            Assert.Equal(2, new BackendRegistry(registrations).Registrations.Count);
        }
    }

    [Fact]
    public void Registry_RejectsExactStoreUnderAnotherPrefix()
    {
        var store = _temp.Sub("store");
        var parent = FileCraftStore.GetStoreUri(_temp.Path).Value + "/";

        Assert.Throws<ArgumentException>(() => new BackendRegistry(
        [
            new FileBackendRegistration([store]),
            new StdioBackendRegistration([parent], ["python-backend"]),
        ]));
    }

    [Fact]
    public async Task Registry_SelectsEitherBackend_AndRaisesUnsupportedScheme()
    {
        var folder = _temp.Sub("store");
        _ = new StoreBuilder(folder);
        var file = new FileBackendRegistration([folder]);
        var stdio = new StdioBackendRegistration(["csp+https://github.com/"], ["python-backend"]);
        var registry = new BackendRegistry([file, stdio]);
        var store = FileCraftStore.GetStoreUri(folder);

        Assert.Same(file, registry.Select(store));
        Assert.Same(stdio, registry.Select(StoreUri.Parse("csp+https://github.com/alice/crafts")));
        var ex = Assert.Throws<UnsupportedSchemeException>(() => registry.Select(StoreUri.Parse("csp+https://gitlab.com/alice/crafts")));
        Assert.Equal("backend_scope_mismatch", UnsupportedSchemeException.Reason);
        Assert.Equal("csp+https://gitlab.com/alice/crafts", ex.Store.Value);

        var backend = await registry.Select(store).CreateBackendAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("sample-store", backend.Resolve(store).Name);
    }

    [Fact]
    public void FromJson_ReadsTheRegistrationSchema()
    {
        var registration = StdioBackendRegistration.FromJson(JsonNode.Parse("""
            {"uri_prefixes": ["csp+file:///srv/crafts/"], "transport": "stdio", "command": ["csp-backend-file", "serve", "--stdio", "--root", "/srv/crafts"]}
            """)!.AsObject());

        Assert.Equal(["csp+file:///srv/crafts/"], registration.UriPrefixes);
        Assert.Equal("csp-backend-file", registration.Command[0]);
        Assert.Equal(5, registration.Command.Count);
    }

    [Theory]
    [InlineData("""{"uri_prefixes": ["csp+file:///srv/"], "transport": "http", "endpoint_template": "https://example.com/{location}"}""")]
    [InlineData("""{"uri_prefixes": ["csp+file:///srv/"], "transport": "stdio", "command": []}""")]
    [InlineData("""{"uri_prefixes": ["csp+file:///srv/"], "transport": "stdio", "command": [""]}""")]
    [InlineData("""{"uri_prefixes": [], "transport": "stdio", "command": ["x"]}""")]
    [InlineData("""{"uri_prefixes": ["csp+file:///srv"], "transport": "stdio", "command": ["x"]}""")]
    [InlineData("""{"uri_prefixes": ["csp+file:///srv/"], "command": ["x"]}""")]
    [InlineData("""{"uri_prefixes": ["csp+file:///srv/"], "transport": "stdio", "command": ["x"], "env": {}}""")]
    public void FromJson_RejectsInvalidRegistrations(string json)
    {
        Assert.Throws<FormatException>(() => StdioBackendRegistration.FromJson(JsonNode.Parse(json)!.AsObject()));
    }
}
