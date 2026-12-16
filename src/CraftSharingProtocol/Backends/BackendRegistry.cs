using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Backends;

/// <summary>
/// The trusted backend registrations of a client (protocol 2.1.1). Overlapping scopes are rejected before any
/// backend starts, and selection never falls back to installation order.
/// </summary>
public sealed class BackendRegistry
{
    /// <summary>Validates the registrations.</summary>
    /// <param name="registrations">The registrations.</param>
    /// <exception cref="ArgumentException">Two registrations overlap, including an exact store covered by another prefix.</exception>
    public BackendRegistry(IEnumerable<BackendRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        var list = registrations.ToArray();
        for (var i = 0; i < list.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(list[i], nameof(registrations));
            for (var j = 0; j < i; j++)
            {
                if (list[i].Overlaps(list[j]))
                {
                    throw new ArgumentException($"Registrations {j} and {i} have overlapping URI prefixes.", nameof(registrations));
                }
            }
        }

        Registrations = list;
    }

    /// <summary>The registrations in configuration order.</summary>
    public IReadOnlyList<BackendRegistration> Registrations { get; }

    /// <summary>Selects the registration whose scope covers <paramref name="store"/>.</summary>
    /// <param name="store">A normalized StoreUri.</param>
    /// <returns>The only covering registration.</returns>
    /// <exception cref="UnsupportedSchemeException">No registration covers the store.</exception>
    public BackendRegistration Select(StoreUri store) =>
        Registrations.FirstOrDefault(r => r.Covers(store)) ?? throw new UnsupportedSchemeException(store);
}
