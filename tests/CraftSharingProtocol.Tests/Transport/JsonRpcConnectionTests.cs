using System.Text.Json.Nodes;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Tests.Transport;

public sealed class JsonRpcConnectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Invoke_SendsJsonRpcRequest_AndReturnsResult()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);

        var call = connection.InvokeAsync("stores/resolve", new JsonObject { ["uri"] = "csp+file:///s" }, Ct);
        var request = await pair.ReadLineAsync();
        await pair.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"ok\":true}}\n");

        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"stores/resolve\",\"params\":{\"uri\":\"csp+file:///s\"}}", request);
        Assert.Equal("{\"ok\":true}", (await call)!.ToJsonString());
    }

    [Fact]
    public async Task Invoke_OmitsParamsWhenNull()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);

        _ = connection.InvokeAsync("rpc.discover", null, Ct);
        var request = await pair.ReadRequestAsync();

        Assert.False(request.ContainsKey("params"));
    }

    [Fact]
    public async Task Invoke_MatchesOutOfOrderResponses()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        var calls = new[] { connection.InvokeAsync("a", null, Ct), connection.InvokeAsync("b", null, Ct), connection.InvokeAsync("c", null, Ct) };
        var ids = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add((long)(await pair.ReadRequestAsync())["id"]!);
        }

        foreach (var id in new[] { ids[2], ids[0], ids[1] })
        {
            await pair.WriteAsync($"{{\"jsonrpc\":\"2.0\",\"result\":\"r{id}\",\"id\":{id}}}\n");
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal($"r{ids[i]}", (await calls[i])!.GetValue<string>());
        }
    }

    [Fact]
    public async Task UnknownId_IsAProtocolError_ForEveryPendingCall()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        var call = connection.InvokeAsync("a", null, Ct);
        await pair.ReadRequestAsync();

        await pair.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":99,\"result\":null}\n");

        var ex = await Assert.ThrowsAsync<JsonRpcProtocolException>(() => call);
        var later = await Assert.ThrowsAsync<JsonRpcProtocolException>(() => connection.InvokeAsync("b", null, Ct));
        Assert.Same(ex, later);
    }

    [Fact]
    public async Task DuplicateId_IsAProtocolError()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        var first = connection.InvokeAsync("a", null, Ct);
        await pair.ReadRequestAsync();
        var second = connection.InvokeAsync("b", null, Ct);
        await pair.ReadRequestAsync();

        await pair.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":1}\n{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":2}\n");

        Assert.Equal(1, (await first)!.GetValue<int>());
        await Assert.ThrowsAsync<JsonRpcProtocolException>(() => second);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("[{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":1}]")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"id\":1,\"result\":1}")]
    [InlineData("{\"id\":1,\"result\":1}")]
    [InlineData("{\"jsonrpc\":\"1.0\",\"id\":1,\"result\":1}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":1,\"error\":{\"code\":1,\"message\":\"m\"}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"result\":1}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":null,\"result\":1}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"1\",\"result\":1}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1.0,\"result\":1}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":\"1001\",\"message\":\"m\"}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":1001}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":99999999999,\"message\":\"m\"}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":\"boom\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"method\":\"log\",\"params\":{}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"ask\"}")]
    public async Task MalformedResponse_IsAProtocolError(string line)
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        var call = connection.InvokeAsync("a", null, Ct);
        await pair.ReadRequestAsync();

        await pair.WriteAsync(line + "\n");

        await Assert.ThrowsAsync<JsonRpcProtocolException>(() => call);
    }

    [Fact]
    public async Task Cancel_StopsWaiting_DiscardsLateResponse_AndKeepsStreamUsable()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        using var cancel = new CancellationTokenSource();
        var cancelled = connection.InvokeAsync("slow", null, cancel.Token);
        await pair.ReadRequestAsync();

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        var next = connection.InvokeAsync("fast", null, Ct);
        await pair.ReadRequestAsync();
        await pair.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":\"late\"}\n{\"jsonrpc\":\"2.0\",\"id\":2,\"result\":\"fast\"}\n");

        Assert.Equal("fast", (await next)!.GetValue<string>());
    }

    [Fact]
    public async Task Cancel_BeforeSend_SendsNothing()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.InvokeAsync("a", null, new CancellationToken(canceled: true)));
        _ = connection.InvokeAsync("b", null, Ct);

        Assert.Equal("b", (string?)(await pair.ReadRequestAsync())["method"]);
    }

    [Fact]
    public async Task NullIdError_FailsPendingCalls_AndKeepsConnection()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        var call = connection.InvokeAsync("a", null, Ct);
        await pair.ReadRequestAsync();

        await pair.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32600,\"message\":\"Invalid Request\"}}\n");
        await Assert.ThrowsAsync<JsonRpcInvalidRequestException>(() => call);

        var next = connection.InvokeAsync("b", null, Ct);
        await pair.ReadRequestAsync();
        await pair.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"result\":true}\n");
        Assert.True((await next)!.GetValue<bool>());
    }

    [Fact]
    public async Task OversizedRequest_IsRejectedLocally_AndKeepsConnection()
    {
        await using var pair = new PipePair(64);
        await using var connection = new JsonRpcConnection(pair.Transport);

        var ex = await Assert.ThrowsAsync<TransportException>(
            () => connection.InvokeAsync("a", new JsonObject { ["x"] = new string('x', 100) }, Ct));
        var next = connection.InvokeAsync("b", null, Ct);
        var request = await pair.ReadRequestAsync();
        await pair.WriteAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{request["id"]},\"result\":0}}\n");

        Assert.Equal(TransportFailure.OutgoingMessageTooLarge, ex.Reason);
        Assert.Equal(0, (await next)!.GetValue<int>());
    }

    [Fact]
    public async Task EndOfOutput_FailsPendingCalls()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        var call = connection.InvokeAsync("a", null, Ct);
        await pair.ReadRequestAsync();

        pair.CloseServerOutput();

        var ex = await Assert.ThrowsAsync<TransportException>(() => call);
        Assert.Equal(TransportFailure.OutputClosed, ex.Reason);
    }

    [Fact]
    public async Task Dispose_FailsPendingCalls()
    {
        await using var pair = new PipePair();
        var connection = new JsonRpcConnection(pair.Transport);
        var call = connection.InvokeAsync("a", null, Ct);
        await pair.ReadRequestAsync();

        var dispose = connection.DisposeAsync().AsTask();
        pair.CloseServerOutput();
        await dispose;

        var ex = await Assert.ThrowsAsync<TransportException>(() => call);
        Assert.Equal(TransportFailure.Closed, ex.Reason);
    }

    [Fact]
    public async Task Invoke_RejectsScalarParams()
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);

        await Assert.ThrowsAsync<ArgumentException>(() => connection.InvokeAsync("a", JsonValue.Create(1), Ct));
    }
}
