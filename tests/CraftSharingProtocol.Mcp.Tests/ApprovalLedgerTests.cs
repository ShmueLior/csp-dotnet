using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Mcp.Approval;

namespace CraftSharingProtocol.Mcp.Tests;

public sealed class ApprovalLedgerTests : IDisposable
{
    private static readonly CraftUri s_pinned = FakeBackend.Pinned(FakeBackend.Store("a"));
    private static readonly RevisionDigest s_digest = RevisionDigest.Parse(FakeBackend.Digest);
    private static readonly RevisionDigest s_other = RevisionDigest.Parse("sha256:" + new string('e', 64));

    private readonly string _dir = Directory.CreateTempSubdirectory("csp-c10-").FullName;
    private readonly ApprovalLedger _ledger;

    public ApprovalLedgerTests() => _ledger = new ApprovalLedger(Path.Combine(_dir, "nested", "approvals.jsonl"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void DefaultPath_IsUnderLocalApplicationData()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(root, "csp-dotnet", "approvals.jsonl"), ApprovalLedger.DefaultPath());
    }

    [Fact]
    public void Find_MissingFile_IsNull() => Assert.Null(_ledger.Find(s_digest, "guide"));

    [Fact]
    public void Record_ThenFind_MatchesOnlyTheExactDigestAndScope()
    {
        _ledger.Record(ApprovalRecord.ForGuide(s_pinned, s_digest, ApprovalRecord.ElicitationMethod));

        var found = _ledger.Find(s_digest, "guide");
        Assert.NotNull(found);
        Assert.Equal(ApprovalRecord.ElicitationMethod, found.Method);
        Assert.Equal(Environment.UserName, found.Reviewer);
        Assert.Null(_ledger.Find(s_other, "guide"));
        Assert.Null(_ledger.Find(s_digest, "assets"));
    }

    [Fact]
    public void Record_AppendsAndKeepsEarlierLines()
    {
        _ledger.Record(ApprovalRecord.ForGuide(s_pinned, s_digest, ApprovalRecord.CliMethod));
        _ledger.Record(ApprovalRecord.ForGuide(s_pinned, s_other, ApprovalRecord.CliMethod));

        var lines = File.ReadAllLines(_ledger.Path);
        Assert.Equal(2, lines.Length);
        Assert.Contains(FakeBackend.Digest, lines[0], StringComparison.Ordinal);
        Assert.NotNull(_ledger.Find(s_digest, "guide"));
        Assert.NotNull(_ledger.Find(s_other, "guide"));
    }

    [Fact]
    public void Find_IgnoresDamagedLinesPrefixesAndUnknownMethods()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_ledger.Path)!);
        File.WriteAllLines(_ledger.Path,
        [
            "{not json",
            $"{{\"digest\":\"{FakeBackend.Digest[..20]}\",\"scope\":\"guide\",\"method\":\"human:cli\",\"at\":\"2026-12-17T00:00:00Z\",\"reviewer\":\"x\",\"craft\":\"c\"}}",
            $"{{\"digest\":\"{FakeBackend.Digest}\",\"scope\":\"guide\",\"method\":\"model:self\",\"at\":\"2026-12-17T00:00:00Z\",\"reviewer\":\"x\",\"craft\":\"c\"}}",
        ]);

        Assert.Null(_ledger.Find(s_digest, "guide"));
    }

    [Fact]
    public void Record_RejectsAnythingButAFullDigest() =>
        Assert.Throws<ArgumentException>(() => _ledger.Record(new ApprovalRecord("sha256:0123", "guide", ApprovalRecord.CliMethod, DateTimeOffset.UtcNow, "me", "c")));
}
