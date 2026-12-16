using System.Text;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;
using CraftSharingProtocol.State;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Feeds <c>input.entries</c> to a fresh in-memory consumer state. Every entry before the last is setup and must be accepted;
/// the verdict is whether the last entry is accepted. A rejection must keep the last accepted entry.
/// </summary>
internal sealed class IndexHistoryHandler : IOperationHandler
{
    public string Operation => "index_history";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var input = testCase.Input;
        var store = StoreUri.Parse(input.GetProperty("store").GetString()!);
        var id = CraftId.Parse(input.GetProperty("id").GetString()!);
        var state = new InMemoryConsumerStateStore();
        var entries = input.GetProperty("entries").EnumerateArray().ToArray();

        foreach (var entry in entries[..^1])
        {
            var setup = Parse(entry) ?? throw new InvalidOperationException("A setup entry is not a valid Craft index.");
            if (!state.ObserveIndex(store, setup).Accepted)
            {
                throw new InvalidOperationException("A setup entry was rejected.");
            }
        }

        var before = state.Find(store, id)?.Index;
        var final = Parse(entries[^1]);
        if (final is null)
        {
            return CaseOutcome.Executed(false);
        }

        var accepted = state.ObserveIndex(store, final).Accepted;
        if (!accepted && !ReferenceEquals(state.Find(store, id)?.Index, before))
        {
            throw new InvalidOperationException("A rejection must keep the last accepted entry.");
        }

        return CaseOutcome.Executed(accepted);
    }

    private static CraftIndex? Parse(System.Text.Json.JsonElement entry) =>
        CraftIndex.TryParse(StrictJson.ParseObject(Encoding.UTF8.GetBytes(entry.GetRawText()), int.MaxValue), out var index, out _) ? index : null;
}
