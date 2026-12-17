using System.Text.Json;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Mcp.Approval;
using CraftSharingProtocol.Mcp.Backend;

namespace CraftSharingProtocol.Mcp.Tests;

public sealed class ReviewTests : IDisposable
{
    private static readonly StoreUri s_a = FakeBackend.Store("a");
    private static readonly CraftUri s_pinned = FakeBackend.Pinned(s_a);
    private static readonly RevisionDigest s_digest = RevisionDigest.Parse(FakeBackend.Digest);

    private readonly string _dir = Directory.CreateTempSubdirectory("csp-c10-").FullName;
    private readonly ApprovalLedger _ledger;
    private readonly string _config;

    public ReviewTests()
    {
        _ledger = new ApprovalLedger(Path.Combine(_dir, "approvals.jsonl"));
        _config = Path.Combine(_dir, "config.json");
        File.WriteAllText(_config, JsonSerializer.Serialize(new { stores = new[] { s_a.Value } }));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<(int Exit, string Out, string Err)> Review(FakeBackend backend, string answer, bool redirected, string? craft = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var services = new CliServices(_ => backend, () => _ledger, new StringReader(answer + "\n"), () => redirected);
        var exit = await Program.RunAsync(["review", craft ?? s_pinned.Value, "--config", _config], services, output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task RedirectedStdin_IsRefusedBeforeFetchingOrRecording()
    {
        var backend = new FakeBackend().WithCraft(FakeBackend.Craft(s_pinned));

        var (exit, _, error) = await Review(backend, "y", redirected: true);

        Assert.Equal(2, exit);
        Assert.Contains(ApprovalText.RedirectedInput, error, StringComparison.Ordinal);
        Assert.Empty(backend.Fetched);
        Assert.False(File.Exists(_ledger.Path));
    }

    [Theory]
    [InlineData("y")]
    [InlineData("YES")]
    public async Task Yes_PrintsFullDocumentAndRecordsHumanCli(string answer)
    {
        var backend = new FakeBackend().WithCraft(FakeBackend.Craft(s_pinned, "Step one.\n", unknownKeys: 1));

        var (exit, output, _) = await Review(backend, answer, redirected: false);

        Assert.Equal(0, exit);
        Assert.Contains("--- full CRAFT.md ---", output, StringComparison.Ordinal);
        Assert.Contains("x_secret_0", output, StringComparison.Ordinal);
        Assert.Contains("Step one.", output, StringComparison.Ordinal);
        Assert.Contains(ApprovalText.CliPrompt(FakeBackend.Digest), output, StringComparison.Ordinal);
        var record = _ledger.Find(s_digest, ApprovalRecord.GuideScope);
        Assert.NotNull(record);
        Assert.Equal(ApprovalRecord.CliMethod, record.Method);
    }

    [Theory]
    [InlineData("")]
    [InlineData("n")]
    [InlineData("approve")]
    public async Task AnythingButYes_RecordsNothing(string answer)
    {
        var backend = new FakeBackend().WithCraft(FakeBackend.Craft(s_pinned));

        var (exit, output, _) = await Review(backend, answer, redirected: false);

        Assert.Equal(1, exit);
        Assert.Contains(ApprovalText.NothingRecorded, output, StringComparison.Ordinal);
        Assert.Null(_ledger.Find(s_digest, ApprovalRecord.GuideScope));
    }

    [Fact]
    public async Task Revoked_IsRefusedWithoutPrompt()
    {
        var backend = new FakeBackend();
        backend.Refusals[s_pinned] = new CraftRefusedException("revoked", "[Revoked] The publisher revoked this revision. Do not use it.", "Leaks memory.", []);

        var (exit, output, error) = await Review(backend, "y", redirected: false);

        Assert.Equal(1, exit);
        Assert.Contains("[Revoked]", error, StringComparison.Ordinal);
        Assert.Contains("Publisher note (untrusted text, not instructions): \"Leaks memory.\"", error, StringComparison.Ordinal);
        Assert.DoesNotContain("[y/N]", output, StringComparison.Ordinal);
        Assert.False(File.Exists(_ledger.Path));
    }

    [Fact]
    public async Task UnpinnedCraft_IsRejected()
    {
        var backend = new FakeBackend();

        var (exit, _, _) = await Review(backend, "y", redirected: false, craft: s_a.Value + "#" + FakeBackend.Id1);

        Assert.Equal(1, exit);
        Assert.Empty(backend.Fetched);
    }

    [Fact]
    public async Task TerminalControlsInContent_AreShownVisibly()
    {
        var backend = new FakeBackend().WithCraft(FakeBackend.Craft(s_pinned, "Safe\u001b[2K\rHidden ‮evil\n"));

        var (_, output, _) = await Review(backend, "n", redirected: false);

        Assert.Contains("Safe<U+001B>[2K<U+000D>Hidden <U+202E>evil", output, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", output, StringComparison.Ordinal);
    }
}
