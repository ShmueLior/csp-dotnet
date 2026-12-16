using System.Text.Json.Nodes;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Tests.Transport;

/// <summary>
/// Tests against a real child process: the test assembly re-launched as <see cref="FakeBackend"/>.
/// </summary>
public sealed class ProcessTransportTests
{
    [Fact]
    public async Task Invoke_RoundTripsThroughProcess_WithLiteralArguments()
    {
        string[] arguments = ["a b", "\"quoted\"", "; echo injected", "$HOME", "%PATH%"];
        await using var connection = new JsonRpcConnection(StdioTransport.Start(FakeBackend.Options(arguments)));

        var echo = await connection.InvokeAsync("echo", new JsonObject { ["x"] = 1 }, TestContext.Current.CancellationToken);
        var args = await connection.InvokeAsync("args", null, TestContext.Current.CancellationToken);

        Assert.Equal("{\"x\":1}", echo!.ToJsonString());
        Assert.Equal(arguments, args!.AsArray().Select(a => a!.GetValue<string>()));
    }

    [Fact]
    public async Task StderrFlood_DoesNotBlockTheBackend_AndKeepsABoundedTail()
    {
        var options = FakeBackend.Options();
        options.StderrTailBytes = 64;
        var transport = StdioTransport.Start(options);
        await using var connection = new JsonRpcConnection(transport);

        var result = await connection.InvokeAsync("stderr", new JsonObject { ["bytes"] = 4 * 1024 * 1024 }, TestContext.Current.CancellationToken);

        Assert.Equal("ok", result!.GetValue<string>());
        await WaitUntilAsync(() => transport.StderrTail.EndsWith("END-OF-FLOOD", StringComparison.Ordinal));
        Assert.Equal(64, transport.StderrTail.Length);
    }

    [Fact]
    public async Task CrashMidRequest_FailsEveryPendingCall_WithExitCodeAndStderrTail()
    {
        await using var connection = new JsonRpcConnection(StdioTransport.Start(FakeBackend.Options()));
        var crash = connection.InvokeAsync("crash", null, TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<TransportException>(() => crash);
        var later = await Assert.ThrowsAsync<TransportException>(() => connection.InvokeAsync("echo", null, TestContext.Current.CancellationToken));

        Assert.Equal(TransportFailure.ProcessExited, ex.Reason);
        Assert.Equal(42, ex.ExitCode);
        Assert.Contains("fatal: boom", ex.StderrTail, StringComparison.Ordinal);
        Assert.Same(ex, later);
    }

    [Fact]
    public async Task OversizedFrameFromProcess_ClosesTheConnection()
    {
        var options = FakeBackend.Options();
        options.MaxMessageBytes = 1024;
        await using var connection = new JsonRpcConnection(StdioTransport.Start(options));

        var ex = await Assert.ThrowsAsync<TransportException>(
            () => connection.InvokeAsync("oversize", new JsonObject { ["bytes"] = 100_000 }, TestContext.Current.CancellationToken));

        Assert.Equal(TransportFailure.IncomingMessageTooLarge, ex.Reason);
        Assert.NotNull(ex.ExitCode);
    }

    [Fact]
    public void Start_MissingExecutable_IsATransportError()
    {
        var options = new StdioTransportOptions(Path.Combine(AppContext.BaseDirectory, "no-such-backend-" + Guid.NewGuid().ToString("N")));

        var ex = Assert.Throws<TransportException>(() => StdioTransport.Start(options));

        Assert.Equal(TransportFailure.StartFailed, ex.Reason);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }
}
