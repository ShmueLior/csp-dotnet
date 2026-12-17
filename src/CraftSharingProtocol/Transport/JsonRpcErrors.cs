using System.Text.Json.Nodes;

namespace CraftSharingProtocol.Transport;

/// <summary>
/// An error response from a backend (JSON-RPC 2.0 error object, protocol-errors.md).
/// </summary>
/// <remarks>
/// Each known code has its own subclass. Codes not in spec 0.19.0 map to <see cref="UnknownJsonRpcErrorException"/>.
/// <see cref="Code"/>, <see cref="RpcMessage"/> and <see cref="ErrorData"/> are kept as received.
/// </remarks>
public abstract class JsonRpcErrorException : Exception
{
    private protected JsonRpcErrorException(int code, string errorName, string rpcMessage, JsonNode? errorData)
        : base($"The backend returned {errorName} ({code}): {rpcMessage}")
    {
        Code = code;
        ErrorName = errorName;
        RpcMessage = rpcMessage;
        ErrorData = errorData;
    }

    /// <summary>The numeric error code.</summary>
    public int Code { get; }

    /// <summary>The standard error name, for example <c>NotFound</c>; <c>Unknown</c> for an unrecognized code.</summary>
    public string ErrorName { get; }

    /// <summary>The <c>message</c> member as received.</summary>
    public string RpcMessage { get; }

    /// <summary>The <c>data</c> member as received, unvalidated; <see langword="null"/> when absent or null.</summary>
    public JsonNode? ErrorData { get; }

    /// <summary>
    /// Maps an error object to its typed exception.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="rpcMessage">The error message.</param>
    /// <param name="errorData">The error data, if any.</param>
    /// <returns>The typed exception for <paramref name="code"/>.</returns>
    public static JsonRpcErrorException Create(int code, string rpcMessage, JsonNode? errorData)
    {
        ArgumentNullException.ThrowIfNull(rpcMessage);
        return code switch
        {
            -32700 => new JsonRpcParseErrorException(rpcMessage, errorData),
            -32600 => new JsonRpcInvalidRequestException(rpcMessage, errorData),
            -32601 => new JsonRpcMethodNotFoundException(rpcMessage, errorData),
            -32602 => new InvalidParameterException(rpcMessage, errorData),
            -32603 => new JsonRpcInternalErrorException(rpcMessage, errorData),
            1001 => new NotFoundException(rpcMessage, errorData),
            1002 => new AlreadyExistsException(rpcMessage, errorData),
            1003 => new PermissionDeniedException(rpcMessage, errorData),
            1004 => new ReadOnlyException(rpcMessage, errorData),
            1005 => new UnsupportedSpecVersionException(rpcMessage, errorData),
            1006 => new InvalidSubmissionException(rpcMessage, errorData),
            1007 => new PreconditionFailedException(rpcMessage, errorData),
            1008 => new InvalidStoredDataException(rpcMessage, errorData),
            1009 => new UnavailableException(rpcMessage, errorData),
            1010 => new UnauthenticatedException(rpcMessage, errorData),
            1011 => new DeletedException(rpcMessage, errorData),
            1012 => new RevokedException(rpcMessage, errorData),
            _ => new UnknownJsonRpcErrorException(code, rpcMessage, errorData),
        };
    }
}

/// <summary>An error code that spec 0.19.0 does not define. The code and details are kept.</summary>
public sealed class UnknownJsonRpcErrorException : JsonRpcErrorException
{
    internal UnknownJsonRpcErrorException(int code, string rpcMessage, JsonNode? errorData)
        : base(code, "Unknown", rpcMessage, errorData)
    {
    }
}

/// <summary>ParseError (-32700): Invalid JSON or UTF-8, duplicate members, non-finite numbers, or a rejected stdio frame.</summary>
public sealed class JsonRpcParseErrorException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = -32700;

    internal JsonRpcParseErrorException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "ParseError", rpcMessage, errorData)
    {
    }
}

/// <summary>InvalidRequest (-32600): The request envelope was invalid.</summary>
public sealed class JsonRpcInvalidRequestException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = -32600;

    internal JsonRpcInvalidRequestException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "InvalidRequest", rpcMessage, errorData)
    {
    }
}

/// <summary>MethodNotFound (-32601): The backend does not implement or expose the method.</summary>
public sealed class JsonRpcMethodNotFoundException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = -32601;

    internal JsonRpcMethodNotFoundException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "MethodNotFound", rpcMessage, errorData)
    {
    }
}

/// <summary>InvalidParameter (-32602): Missing, unknown, wrongly typed or invalid parameters.</summary>
public sealed class InvalidParameterException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = -32602;

    internal InvalidParameterException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "InvalidParameter", rpcMessage, errorData)
    {
    }
}

/// <summary>InternalError (-32603): An unexpected backend failure, an invalid backend result, or a response over the transport limit. A mutation may have been applied.</summary>
public sealed class JsonRpcInternalErrorException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = -32603;

    internal JsonRpcInternalErrorException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "InternalError", rpcMessage, errorData)
    {
    }
}

/// <summary>NotFound (1001): The resource is absent or unavailable to this caller. This is not proof of absence.</summary>
public sealed class NotFoundException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1001;

    internal NotFoundException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "NotFound", rpcMessage, errorData)
    {
    }
}

/// <summary>AlreadyExists (1002): The identity is already reserved, or a permanent record already exists.</summary>
public sealed class AlreadyExistsException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1002;

    internal AlreadyExistsException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "AlreadyExists", rpcMessage, errorData)
    {
    }
}

/// <summary>PermissionDenied (1003): The caller is not authorized for the operation.</summary>
public sealed class PermissionDeniedException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1003;

    internal PermissionDeniedException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "PermissionDenied", rpcMessage, errorData)
    {
    }
}

/// <summary>ReadOnly (1004): The store does not accept mutations.</summary>
public sealed class ReadOnlyException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1004;

    internal ReadOnlyException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "ReadOnly", rpcMessage, errorData)
    {
    }
}

/// <summary>UnsupportedSpecVersion (1005): The CSP specification version is unsupported.</summary>
public sealed class UnsupportedSpecVersionException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1005;

    internal UnsupportedSpecVersionException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "UnsupportedSpecVersion", rpcMessage, errorData)
    {
    }
}

/// <summary>InvalidSubmission (1006): Submitted content violates format, integrity, or the destination publication policy.</summary>
public sealed class InvalidSubmissionException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1006;

    internal InvalidSubmissionException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "InvalidSubmission", rpcMessage, errorData)
    {
    }
}

/// <summary>PreconditionFailed (1007): The reviewed resource state no longer satisfies the operation precondition.</summary>
public sealed class PreconditionFailedException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1007;

    internal PreconditionFailedException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "PreconditionFailed", rpcMessage, errorData)
    {
    }
}

/// <summary>InvalidStoredData (1008): Persisted content or metadata cannot be validated.</summary>
public sealed class InvalidStoredDataException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1008;

    internal InvalidStoredDataException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "InvalidStoredData", rpcMessage, errorData)
    {
    }
}

/// <summary>Unavailable (1009): The backend or a required dependency cannot complete the operation at present.</summary>
public sealed class UnavailableException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1009;

    internal UnavailableException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "Unavailable", rpcMessage, errorData)
    {
    }
}

/// <summary>Unauthenticated (1010): The caller has no valid authentication.</summary>
public sealed class UnauthenticatedException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1010;

    internal UnauthenticatedException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "Unauthenticated", rpcMessage, errorData)
    {
    }
}

/// <summary>Deleted (1011): The Craft or revision was deleted.</summary>
public sealed class DeletedException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1011;

    internal DeletedException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "Deleted", rpcMessage, errorData)
    {
    }
}

/// <summary>Revoked (1012): An unpinned fetch selected the Craft's revoked default revision.</summary>
public sealed class RevokedException : JsonRpcErrorException
{
    /// <summary>The error code.</summary>
    public const int ErrorCode = 1012;

    internal RevokedException(string rpcMessage, JsonNode? errorData)
        : base(ErrorCode, "Revoked", rpcMessage, errorData)
    {
    }
}
