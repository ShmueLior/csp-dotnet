using System.Text;
using CraftSharingProtocol.Integrity;

namespace CraftSharingProtocol.Tests.Integrity;

public sealed class VerifiedManifestTests
{
    private static readonly RevisionBuilder Builder = new RevisionBuilder().Asset("scripts/run.sh", "echo hi\n", executable: true);

    private static VerifiedManifest Manifest() => RevisionVerifier.VerifyManifest(Builder.ManifestBytes(), Builder.Digest());

    [Fact]
    public void VerifyAsset_MatchingBytes_Passes() =>
        Manifest().VerifyAsset("scripts/run.sh", Encoding.UTF8.GetBytes("echo hi\n"), executable: true);

    [Theory]
    [InlineData("echo ho\n", true)]
    [InlineData("echo hi\n\n", true)]
    [InlineData("echo hi\n", false)]
    public void VerifyAsset_Mismatch_FailsOnFileIntegrity(string text, bool executable)
    {
        var ex = Assert.Throws<RevisionVerificationException>(() => Manifest().VerifyAsset("scripts/run.sh", Encoding.UTF8.GetBytes(text), executable));
        Assert.Equal(VerificationStep.FileIntegrity, ex.Step);
    }

    [Theory]
    [InlineData("CRAFT.md")]
    [InlineData("craft_manifest.json")]
    [InlineData("scripts/other.sh")]
    [InlineData("Scripts/run.sh")]
    public void VerifyAsset_NotAListedAsset_FailsOnFileSet(string path)
    {
        var ex = Assert.Throws<RevisionVerificationException>(() => Manifest().VerifyAsset(path, [], false));
        Assert.Equal(VerificationStep.FileSet, ex.Step);
    }

    [Fact]
    public async Task ReadFileAsync_ReturnsVerifiedBytes()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("echo hi\n"));
        var bytes = await Manifest().ReadFileAsync("scripts/run.sh", stream, executable: true, TestContext.Current.CancellationToken);
        Assert.Equal("echo hi\n", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public async Task ReadFileAsync_OversizedFile_StopsAfterDeclaredSize()
    {
        using var stream = new EndlessStream();
        var ex = await Assert.ThrowsAsync<RevisionVerificationException>(() =>
            Manifest().ReadFileAsync("scripts/run.sh", stream, executable: true, TestContext.Current.CancellationToken));

        Assert.Equal(VerificationStep.FileIntegrity, ex.Step);
        Assert.Equal(8 + 1, stream.BytesRead);
    }

    [Fact]
    public async Task ReadFileAsync_ShortFile_Fails()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("echo"));
        var ex = await Assert.ThrowsAsync<RevisionVerificationException>(() =>
            Manifest().ReadFileAsync("scripts/run.sh", stream, executable: true, TestContext.Current.CancellationToken));
        Assert.Equal(VerificationStep.FileIntegrity, ex.Step);
    }

    private sealed class EndlessStream : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'x', offset, count);
            BytesRead += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
