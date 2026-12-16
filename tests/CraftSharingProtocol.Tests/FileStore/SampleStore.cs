using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Tests.FileStore;

/// <summary>
/// The checked-in sample store under <c>FileStore/SampleStore</c>. Its <c>csp_store.json</c> carries the placeholder
/// <see cref="PlaceholderUri"/>; tests copy it and write the copy's canonical URI. Regenerate it with
/// <c>CSP_WRITE_SAMPLE_STORE=1</c> (see <see cref="SampleStoreGenerator.Generate"/>).
/// </summary>
internal static class SampleStore
{
    public const string PlaceholderUri = "csp+file:///sample-store";

    public static readonly CraftId Retry = CraftId.Parse("craft_1j9evw7s108eqsv26dtghb6qm7");
    public static readonly CraftId Logger = CraftId.Parse("craft_4a2dfdg1zf8z0bc41zhyx5e31n");
    public static readonly CraftId Leaky = CraftId.Parse("craft_6mv7feb8178ap9hxny3ck4skvj");
    public static readonly CraftId Gone = CraftId.Parse("craft_0fr1tvga338grr8xd0dz0zh6gz");
    public static readonly CraftId Deploy = CraftId.Parse("craft_4h68bg04h78m095y1p3809b8zn");

    /// <summary>A deleted revision of <see cref="Deploy"/>. Its files are gone.</summary>
    public static readonly RevisionDigest DeployDeleted = RevisionDigest.Parse("sha256:" + new string('d', 64));

    public static string CheckedInFolder => Path.GetFullPath(Path.Combine(
        Yaml.FrontmatterSplitTests.SpecDirectory(), "..", "..", "tests", "CraftSharingProtocol.Tests", "FileStore", "SampleStore"));

    /// <summary>Writes the sample store into <paramref name="folder"/>.</summary>
    public static void Write(string folder, string uri)
    {
        var store = new StoreBuilder(folder, uri);
        store.WriteBytes("README.md", Encoding.UTF8.GetBytes("# Sample store\n\nA small CSP store for csp-dotnet tests.\n"));
        store.WriteBytes("crafts_catalog.json", Encoding.UTF8.GetBytes("not a catalog: ignored\n"));
        store.WriteBytes("crafts/not-a-craft/notes.txt", Encoding.UTF8.GetBytes("unrecognized: ignored\n"));

        var retry = store.Revision(Retry, StoreBuilder.Metadata(
            Retry, "retry-helper", "Bound retries with exponential backoff.", ["Transient failures in HTTP clients"], ["reliability", "http"]),
            "Retry at most three times.\n");
        store.WriteIndex(Retry, StoreBuilder.Index(Retry, retry));

        var logger = store.Revision(Logger, StoreBuilder.Metadata(
            Logger, "old-logger", "Log every retry to a text file.", ["Legacy services"], ["logging"]));
        var loggerIndex = StoreBuilder.Index(Logger, logger, StoreBuilder.Day2);
        loggerIndex["deprecated"] = StoreBuilder.Marker("Use structured logging instead.");
        store.WriteIndex(Logger, loggerIndex);

        var leaky = store.Revision(Leaky, StoreBuilder.Metadata(
            Leaky, "leaky-cache", "Cache retry results forever.", ["Caching"], ["reliability"]));
        var leakyIndex = StoreBuilder.Index(Leaky, leaky, StoreBuilder.Day2);
        ((JsonObject)leakyIndex["revisions"]![leaky.Value]!)["revoked"] = StoreBuilder.Marker("Leaks memory.");
        store.WriteIndex(Leaky, leakyIndex);

        store.Revision(Gone, StoreBuilder.Metadata(Gone, "gone-craft", "Deleted later."));
        Directory.Delete(store.PathOf($"crafts/{Gone}/revisions"), recursive: true);
        store.WriteJson($"crafts/{Gone}/craft_index.json", StoreBuilder.Tombstone(Gone));

        var deployOld = store.Revision(Deploy, StoreBuilder.Metadata(
            Deploy, "deploy-checklist", "Check before deploying. Retry later.", ["Production deploys"], ["ops"]), "Old checklist.\n");
        var deploy = store.Revision(Deploy, StoreBuilder.Metadata(
            Deploy, "deploy-checklist", "Check before deploying.", ["Production deploys"], ["ops"], ["github.com/alice", "github.com/bob"]),
            "Current checklist.\n");
        var deployIndex = StoreBuilder.Index(Deploy, deploy, StoreBuilder.Day2, deployOld, DeployDeleted);
        ((JsonObject)deployIndex["revisions"]![deployOld.Value]!)["revoked"] = StoreBuilder.Marker("Skips the smoke test.");
        ((JsonObject)deployIndex["revisions"]![DeployDeleted.Value]!)["deleted"] = StoreBuilder.Marker("Contained a secret.");
        store.WriteIndex(Deploy, deployIndex);
    }

    /// <summary>Copies the checked-in store into <paramref name="folder"/> and writes the copy's canonical URI.</summary>
    public static string CopyTo(string folder)
    {
        var source = Path.Combine(CheckedInFolder, ".csp_store");
        var target = Path.Combine(folder, ".csp_store");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        var uri = CraftSharingProtocol.FileStore.FileCraftStore.GetStoreUri(folder).Value;
        var metadataPath = Path.Combine(target, "csp_store.json");
        var text = File.ReadAllText(metadataPath).Replace(PlaceholderUri, uri, StringComparison.Ordinal);
        File.WriteAllText(metadataPath, text, new UTF8Encoding(false));
        return uri;
    }
}
