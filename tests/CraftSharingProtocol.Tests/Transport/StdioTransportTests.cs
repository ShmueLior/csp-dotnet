using System.Text;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Tests.Transport;

public sealed class StdioTransportTests
{
    private const int Limit = 32;

    [Fact]
    public async Task Receive_AcceptsFrameExactlyAtLimit()
    {
        await using var pair = new PipePair(Limit);
        var payload = new string('a', Limit - 1);
        await pair.WriteAsync(payload + "\n");

        var frame = await pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(payload, Encoding.UTF8.GetString(frame));
    }

    [Fact]
    public async Task Receive_RejectsFrameOneByteOverLimit_WithoutReadingFurther()
    {
        await using var pair = new PipePair(Limit);
        await pair.WriteAsync(new string('a', Limit) + "\n" + new string('b', 200));

        var ex = await Assert.ThrowsAsync<TransportException>(() => pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(TransportFailure.IncomingMessageTooLarge, ex.Reason);
        Assert.True(pair.ClientOutput.BytesRead <= Limit + 1, $"Read {pair.ClientOutput.BytesRead} bytes.");
    }

    [Fact]
    public async Task Receive_RejectsLongLineWithoutNewline()
    {
        await using var pair = new PipePair(Limit);
        await pair.WriteAsync(new string('a', Limit * 3));

        var ex = await Assert.ThrowsAsync<TransportException>(() => pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(TransportFailure.IncomingMessageTooLarge, ex.Reason);
        Assert.True(pair.ClientOutput.BytesRead <= Limit + 1);
    }

    [Fact]
    public async Task Receive_FailsOnUnterminatedFrame()
    {
        await using var pair = new PipePair(Limit);
        await pair.WriteAsync("{\"partial\":");
        pair.CloseServerOutput();

        var ex = await Assert.ThrowsAsync<TransportException>(() => pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(TransportFailure.UnterminatedFrame, ex.Reason);
    }

    [Fact]
    public async Task Receive_FailsOnEndOfOutput_AndStaysFaulted()
    {
        await using var pair = new PipePair(Limit);
        pair.CloseServerOutput();

        var first = await Assert.ThrowsAsync<TransportException>(() => pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken).AsTask());
        var second = await Assert.ThrowsAsync<TransportException>(() => pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(TransportFailure.OutputClosed, first.Reason);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task Receive_SplitsAndJoinsFramesAcrossWrites()
    {
        await using var pair = new PipePair(Limit);
        await pair.WriteAsync("one\ntw");
        var one = await pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken);
        await pair.WriteAsync("o\n\nthree\n");

        Assert.Equal("one", Encoding.UTF8.GetString(one));
        Assert.Equal("two", Encoding.UTF8.GetString(await pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(await pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal("three", Encoding.UTF8.GetString(await pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Receive_GrowsBufferUpToLimit()
    {
        const int limit = 300_000;
        await using var pair = new PipePair(limit);
        var payload = new string('z', limit - 1);
        var write = Task.Run(() => pair.WriteAsync(payload + "\n"), TestContext.Current.CancellationToken);

        var frame = await pair.Transport.ReceiveAsync(TestContext.Current.CancellationToken);
        await write;

        Assert.Equal(limit - 1, frame.Length);
    }

    [Fact]
    public async Task Send_WritesOneLine()
    {
        await using var pair = new PipePair(Limit);

        await pair.Transport.SendAsync("{\"a\":1}"u8.ToArray(), TestContext.Current.CancellationToken);

        Assert.Equal("{\"a\":1}", await pair.ReadLineAsync());
    }

    [Fact]
    public async Task Send_RejectsMessageOverLimit_AndStaysUsable()
    {
        await using var pair = new PipePair(Limit);

        var ex = await Assert.ThrowsAsync<TransportException>(() => pair.Transport.SendAsync(new byte[Limit], TestContext.Current.CancellationToken).AsTask());
        await pair.Transport.SendAsync(Encoding.ASCII.GetBytes(new string('a', Limit - 1)), TestContext.Current.CancellationToken);

        Assert.Equal(TransportFailure.OutgoingMessageTooLarge, ex.Reason);
        Assert.Equal(new string('a', Limit - 1), await pair.ReadLineAsync());
    }

    [Fact]
    public async Task Send_RejectsEmbeddedNewline()
    {
        await using var pair = new PipePair(Limit);

        await Assert.ThrowsAsync<ArgumentException>(() => pair.Transport.SendAsync("a\nb"u8.ToArray(), TestContext.Current.CancellationToken).AsTask());
    }

    [Fact]
    public void StderrTail_KeepsOnlyTheLastBytes()
    {
        var tail = new StderrTail(8);
        tail.Append("hello "u8);
        tail.Append("world, this is long"u8);
        tail.Append("!"u8);

        Assert.Equal("is long!", tail.ToString());
        Assert.Equal(26, tail.TotalBytes);
    }

    [Fact]
    public void StderrTail_ZeroCapacityKeepsNothing()
    {
        var tail = new StderrTail(0);
        tail.Append("data"u8);

        Assert.Equal(string.Empty, tail.ToString());
    }
}
