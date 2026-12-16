using CraftSharingProtocol.State;
using static CraftSharingProtocol.Tests.TestIndexes;

namespace CraftSharingProtocol.Tests.State;

/// <summary>The acceptance rules, run against both store implementations.</summary>
public abstract class ConsumerStateRuleTests
{
    protected abstract IConsumerStateStore Create();

    [Fact]
    public void Same_entry_is_accepted_again()
    {
        var store = Create();
        Assert.True(store.ObserveIndex(Store, Index(Day21)).Accepted);
        Assert.True(store.ObserveIndex(Store, Index(Day21)).Accepted);
    }

    [Fact]
    public void Older_updated_at_is_rejected_and_the_last_accepted_state_is_kept()
    {
        var store = Create();
        var newer = Index(Day22, i => i["revisions"]![Digest2] = Publication());
        Assert.True(store.ObserveIndex(Store, newer).Accepted);

        var result = store.ObserveIndex(Store, Index(Day21));
        Assert.Equal(ConsumerStateFault.Rollback, result.Fault);
        Assert.False(result.Accepted);
        Assert.Equal(Day22, store.Find(Store, Id)!.UpdatedAt.Value);
        Assert.Equal(2, store.Find(Store, Id)!.Index!.Revisions.Count);
    }

    [Fact]
    public void Same_updated_at_with_a_different_entry_is_rejected()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day21));
        var result = store.ObserveIndex(Store, Index(Day21, i => i["deprecated"] = Marker(Day21)));
        Assert.Equal(ConsumerStateFault.ConflictingEntry, result.Fault);
        Assert.Null(store.Find(Store, Id)!.Index!.Deprecated);
    }

    [Fact]
    public void Newer_entry_replaces_the_state()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day21));
        Assert.True(store.ObserveIndex(Store, Index(Day22, i => i["deprecated"] = Marker(Day22))).Accepted);
        Assert.NotNull(store.Find(Store, Id)!.Index!.Deprecated);
    }

    [Fact]
    public void Removed_or_rewritten_publication_is_rejected()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day21));

        var removed = Index(Day22, i =>
        {
            i["revisions"] = new System.Text.Json.Nodes.JsonObject { [Digest2] = Publication() };
        }, Digest2);
        Assert.Equal(ConsumerStateFault.PublicationRewritten, store.ObserveIndex(Store, removed).Fault);

        var rewritten = Index(Day22, i => i["revisions"] = new System.Text.Json.Nodes.JsonObject { [Digest1] = Publication("github.com/bob") });
        Assert.Equal(ConsumerStateFault.PublicationRewritten, store.ObserveIndex(Store, rewritten).Fault);
        Assert.Equal(Day21, store.Find(Store, Id)!.UpdatedAt.Value);
    }

    [Fact]
    public void Cleared_deleted_is_rejected_and_the_deletion_is_kept()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day22, i =>
        {
            i["revisions"]![Digest2] = Publication();
            i.Revision(Digest1)["deleted"] = Deleted(Day22);
        }, Digest2));

        var cleared = Index(Day23, i => i["revisions"]![Digest2] = Publication(), Digest2);
        Assert.Equal(ConsumerStateFault.DeletionCleared, store.ObserveIndex(Store, cleared).Fault);
        Assert.NotNull(store.Find(Store, Id)!.Index!.Revisions[D1].Deleted);
    }

    [Fact]
    public void Revoked_removal_is_rejected_unless_the_record_is_newly_deleted()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day21, i =>
        {
            i["revisions"]![Digest2] = Publication();
            i.Revision(Digest1)["revoked"] = Marker(Day21);
        }, Digest2));

        var cleared = Index(Day22, i => i["revisions"]![Digest2] = Publication(), Digest2);
        Assert.Equal(ConsumerStateFault.RevocationCleared, store.ObserveIndex(Store, cleared).Fault);
        Assert.NotNull(store.Find(Store, Id)!.Index!.Revisions[D1].Revoked);

        var deleted = Index(Day22, i =>
        {
            i["revisions"]![Digest2] = Publication();
            i.Revision(Digest1)["deleted"] = Deleted(Day22);
        }, Digest2);
        Assert.True(store.ObserveIndex(Store, deleted).Accepted);
        Assert.Null(store.Find(Store, Id)!.Index!.Revisions[D1].Revoked);
    }

    [Fact]
    public void Revocation_is_kept_after_a_rejected_rollback()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day22, i => i.Revision(Digest1)["revoked"] = Marker(Day22)));
        Assert.False(store.ObserveIndex(Store, Index(Day21)).Accepted);
        Assert.NotNull(store.Find(Store, Id)!.Index!.Revisions[D1].Revoked);
    }

    [Fact]
    public void Tombstone_is_terminal()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day21));
        Assert.True(store.ObserveTombstone(Store, Tombstone(Day22)).Accepted);
        Assert.Null(store.Find(Store, Id)!.Index);
        Assert.NotNull(store.Find(Store, Id)!.Tombstone);

        Assert.Equal(ConsumerStateFault.TombstoneTerminal, store.ObserveIndex(Store, Index(Day23)).Fault);
        Assert.Equal(ConsumerStateFault.TombstoneTerminal, store.ObserveIndex(Store, Index(Day21)).Fault);
        Assert.Equal(ConsumerStateFault.TombstoneTerminal, store.ObserveTombstone(Store, Tombstone(Day23)).Fault);
        Assert.True(store.ObserveTombstone(Store, Tombstone(Day22)).Accepted);
        Assert.NotNull(store.Find(Store, Id)!.Tombstone);
    }

    [Fact]
    public void Tombstone_older_than_the_index_is_a_rollback()
    {
        var store = Create();
        store.ObserveIndex(Store, Index(Day22));
        Assert.Equal(ConsumerStateFault.Rollback, store.ObserveTombstone(Store, Tombstone(Day21)).Fault);
        Assert.NotNull(store.Find(Store, Id)!.Index);
    }

    [Fact]
    public void Self_replacement_is_rejected()
    {
        var store = Create();
        var self = Index(Day22, i => i["deprecated"] = Marker(Day22, StoreText + "#" + IdText));
        Assert.Equal(ConsumerStateFault.SelfReplacement, store.ObserveIndex(Store, self).Fault);
        Assert.Null(store.Find(Store, Id));
    }

    [Fact]
    public void Entries_are_kept_per_store()
    {
        var store = Create();
        var other = CraftSharingProtocol.Identifiers.StoreUri.Parse("csp+https://github.com/bob/work");
        store.ObserveIndex(Store, Index(Day22));
        Assert.True(store.ObserveIndex(other, Index(Day21)).Accepted);
    }
}

public class InMemoryConsumerStateTests : ConsumerStateRuleTests
{
    protected override IConsumerStateStore Create() => new InMemoryConsumerStateStore();
}
