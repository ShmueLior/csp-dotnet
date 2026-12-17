using System.Text.Json.Nodes;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Tests.Transport;

public sealed class JsonRpcErrorTests
{
    public static TheoryData<int, Type, string> Codes => new()
    {
        { -32700, typeof(JsonRpcParseErrorException), "ParseError" },
        { -32600, typeof(JsonRpcInvalidRequestException), "InvalidRequest" },
        { -32601, typeof(JsonRpcMethodNotFoundException), "MethodNotFound" },
        { -32602, typeof(InvalidParameterException), "InvalidParameter" },
        { -32603, typeof(JsonRpcInternalErrorException), "InternalError" },
        { 1001, typeof(NotFoundException), "NotFound" },
        { 1002, typeof(AlreadyExistsException), "AlreadyExists" },
        { 1003, typeof(PermissionDeniedException), "PermissionDenied" },
        { 1004, typeof(ReadOnlyException), "ReadOnly" },
        { 1005, typeof(UnsupportedSpecVersionException), "UnsupportedSpecVersion" },
        { 1006, typeof(InvalidSubmissionException), "InvalidSubmission" },
        { 1007, typeof(PreconditionFailedException), "PreconditionFailed" },
        { 1008, typeof(InvalidStoredDataException), "InvalidStoredData" },
        { 1009, typeof(UnavailableException), "Unavailable" },
        { 1010, typeof(UnauthenticatedException), "Unauthenticated" },
        { 1011, typeof(DeletedException), "Deleted" },
        { 1012, typeof(RevokedException), "Revoked" },
        { -32000, typeof(UnknownJsonRpcErrorException), "Unknown" },
        { 1013, typeof(UnknownJsonRpcErrorException), "Unknown" },
        { 0, typeof(UnknownJsonRpcErrorException), "Unknown" },
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task ErrorResponse_MapsToTypedException_KeepingCodeMessageAndData(int code, Type expected, string name)
    {
        await using var pair = new PipePair();
        await using var connection = new JsonRpcConnection(pair.Transport);
        var call = connection.InvokeAsync("a", null, TestContext.Current.CancellationToken);
        await pair.ReadRequestAsync();

        await pair.WriteAsync(
            $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{{\"code\":{code},\"message\":\"msg {code}\",\"data\":{{\"reason\":\"r\",\"future\":[1]}}}}}}\n");

        var ex = await Assert.ThrowsAnyAsync<JsonRpcErrorException>(() => call);
        Assert.IsType(expected, ex);
        Assert.Equal(code, ex.Code);
        Assert.Equal(name, ex.ErrorName);
        Assert.Equal($"msg {code}", ex.RpcMessage);
        Assert.Equal("{\"reason\":\"r\",\"future\":[1]}", ex.ErrorData!.ToJsonString());
        Assert.Null(ex.ErrorData.Parent);
    }

    [Fact]
    public void Create_WithoutData_KeepsNullData()
    {
        var ex = JsonRpcErrorException.Create(1001, "missing", null);

        Assert.IsType<NotFoundException>(ex);
        Assert.Null(ex.ErrorData);
        Assert.Equal(NotFoundException.ErrorCode, ex.Code);
    }

    [Fact]
    public void Create_KeepsGivenDataNode()
    {
        var data = new JsonObject { ["retry_after"] = 5 };

        var ex = JsonRpcErrorException.Create(1009, "later", data);

        Assert.Same(data, ex.ErrorData);
    }
}
