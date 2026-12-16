using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.State;

/// <summary>
/// A consumer state store kept in one JSON file. Every write goes to a temp file that is then renamed over the state file.
/// A lock per file path serializes writers in one process; the file is reloaded under the lock, so several instances on one path agree.
/// </summary>
public sealed class JsonFileConsumerStateStore : IConsumerStateStore
{
    private const int FormatVersion = 1;

    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.Ordinal);

    private readonly string _path;
    private readonly object _gate;

    /// <summary>Creates a store over <paramref name="path"/>. The file and its folder are created on the first accepted entry.</summary>
    public JsonFileConsumerStateStore(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = Path.GetFullPath(path);
        _gate = Gates.GetOrAdd(OperatingSystem.IsWindows() ? _path.ToUpperInvariant() : _path, static _ => new object());
    }

    /// <summary>The default state file: LocalApplicationData/csp-dotnet/consumer-state.json.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "csp-dotnet", "consumer-state.json");

    /// <inheritdoc />
    public ConsumerStateResult ObserveIndex(StoreUri store, CraftIndex index)
    {
        lock (_gate)
        {
            var engine = Load();
            var result = engine.ObserveIndex(store, index);
            if (result.Accepted)
            {
                Save(engine);
            }

            return result;
        }
    }

    /// <inheritdoc />
    public ConsumerStateResult ObserveTombstone(StoreUri store, CraftTombstone tombstone)
    {
        lock (_gate)
        {
            var engine = Load();
            var result = engine.ObserveTombstone(store, tombstone);
            if (result.Accepted)
            {
                Save(engine);
            }

            return result;
        }
    }

    /// <inheritdoc />
    public ConsumerCraftState? Find(StoreUri store, CraftId id)
    {
        lock (_gate)
        {
            return Load().Find(store, id);
        }
    }

    private ConsumerStateEngine Load()
    {
        var engine = new ConsumerStateEngine();
        if (!File.Exists(_path))
        {
            return engine;
        }

        try
        {
            var file = JsonSerializer.Deserialize(File.ReadAllBytes(_path), ConsumerStateJsonContext.Default.ConsumerStateFile);
            if (file is null || file.Version != FormatVersion)
            {
                throw new InvalidDataException("The consumer state file has an unsupported version.");
            }

            foreach (var record in file.Entries)
            {
                var json = StrictJson.ParseObject(Encoding.UTF8.GetBytes(record.Entry), int.MaxValue);
                var store = StoreUri.Parse(record.Store);
                engine.Load(store, record.Kind switch
                {
                    "index" => new ConsumerCraftState(CraftIndex.Parse(json), null),
                    "tombstone" => new ConsumerCraftState(null, CraftTombstone.Parse(json)),
                    _ => throw new InvalidDataException("The consumer state file has an unknown entry kind."),
                });
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or ResourceValidationException)
        {
            throw new InvalidDataException("The consumer state file is not valid.", ex);
        }

        return engine;
    }

    private void Save(ConsumerStateEngine engine)
    {
        var file = new ConsumerStateFile { Version = FormatVersion };
        foreach (var ((storeValue, _), state) in engine.Entries.OrderBy(e => e.Key.Store, StringComparer.Ordinal).ThenBy(e => e.Key.Craft, StringComparer.Ordinal))
        {
            file.Entries.Add(new ConsumerStateRecord
            {
                Store = storeValue,
                Kind = state.Index is not null ? "index" : "tombstone",
                Entry = Encoding.UTF8.GetString(ConsumerStateEngine.Json(state)),
            });
        }

        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(file, ConsumerStateJsonContext.Default.ConsumerStateFile));
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
