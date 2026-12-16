using System.Reflection;

namespace CraftSharingProtocol.Conformance.Harness;

/// <summary>
/// Maps operation names to handlers. Built by discovery, so enabling an operation never edits this file.
/// </summary>
internal sealed class OperationRegistry
{
    private readonly Dictionary<string, IOperationHandler> _handlers;

    private OperationRegistry(Dictionary<string, IOperationHandler> handlers) => _handlers = handlers;

    /// <summary>Operations that have a handler, sorted.</summary>
    public IReadOnlyList<string> Operations => [.. _handlers.Keys.Order(StringComparer.Ordinal)];

    /// <summary>
    /// Finds every handler in <paramref name="assembly"/> (default: this test assembly):
    /// non-abstract classes implementing <see cref="IOperationHandler"/> with a public parameterless constructor.
    /// </summary>
    public static OperationRegistry Discover(Assembly? assembly = null)
    {
        var handlers = (assembly ?? typeof(OperationRegistry).Assembly)
            .GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                && typeof(IOperationHandler).IsAssignableFrom(t)
                && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (IOperationHandler)Activator.CreateInstance(t)!);
        return FromHandlers(handlers);
    }

    /// <summary>Builds a registry from explicit handlers. Two handlers for one operation is an error.</summary>
    public static OperationRegistry FromHandlers(IEnumerable<IOperationHandler> handlers)
    {
        var map = new Dictionary<string, IOperationHandler>(StringComparer.Ordinal);
        foreach (var handler in handlers)
        {
            if (string.IsNullOrEmpty(handler.Operation))
            {
                throw new InvalidOperationException($"{handler.GetType().Name} has an empty Operation.");
            }

            if (map.TryGetValue(handler.Operation, out var existing))
            {
                throw new InvalidOperationException(
                    $"Operation '{handler.Operation}' has two handlers: {existing.GetType().Name} and {handler.GetType().Name}. Keep one.");
            }

            map.Add(handler.Operation, handler);
        }

        return new OperationRegistry(map);
    }

    /// <summary>Returns the handler for <paramref name="operation"/>, or null when there is none.</summary>
    public IOperationHandler? Find(string operation) => _handlers.GetValueOrDefault(operation);
}
