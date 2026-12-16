using System.Diagnostics.CodeAnalysis;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Mcp.Config;

/// <summary>Maps a normalized <c>csp+file</c> StoreUri to a local directory path.</summary>
internal static class FileStoreLocation
{
    private const string Prefix = "csp+file://";

    internal static bool TryGetPath(StoreUri store, [NotNullWhen(true)] out string? path)
    {
        path = null;
        if (store.Scheme != "csp+file" || !store.Value.StartsWith(Prefix + "/", StringComparison.Ordinal))
        {
            return false; // other schemes, or a UNC-style host
        }

        var raw = Uri.UnescapeDataString(store.Value[Prefix.Length..]);
        if (OperatingSystem.IsWindows() && raw.Length >= 3 && raw[0] == '/' && char.IsAsciiLetter(raw[1]) && raw[2] == ':')
        {
            raw = raw[1..];
        }

        path = raw.Replace('/', Path.DirectorySeparatorChar);
        return true;
    }
}
