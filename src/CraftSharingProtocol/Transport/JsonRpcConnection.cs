using System.Buffers;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Transport;

/// <summary>
/// A JSON-RPC 2.0 client over a <see cref="StdioTransport"/>.
/// </summary>
/// <remarks>
/// Requests use increasing numeric IDs and may complete in any order. Responses are parsed with
/// <see cref="StrictJson"/>. A malformed message, an unknown or duplicate ID, or a backend request or
/// notification closes the connection with a <see cref="JsonRpcProtocolException"/>. Spec 0.19.0 defines
/// no cancellation message, so cancelling a call only stops waiting: its late response is discarded.
/// The connection owns the transport.
/// </remarks>
public sealed class JsonRpcConnection : IAsyncDisposable
{
    private static readonly TimeSpan _shutdownWait = TimeSpan.FromSeconds(5);

    // The wire is UTF-8 JSON, not HTML: keep characters such as '+' and non-ASCII text unescaped.
    private static readonly JsonWriterOptions _writerOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly StdioTransport _transport;
    private readonly object _lock = new();
    private readonly Dictionary<long, TaskCompletionSource<JsonNode?>> _pending = [];
    private readonly HashSet<long> _cancelled = [];
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _readLoop;
    private long _lastId;
    private Exception? _fault;
    private int _disposed;

    /// <summary>Starts reading responses from <paramref name="transport"/>.</summary>
    /// <param name="transport">The transport; disposed with the connection.</param>
    public JsonRpcConnection(StdioTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
        _readLoop = Task.Run(ReadLoopAsync);
    }

    /// <summary>
    /// Sends a request and waits for its response.
    /// </summary>
    /// <param name="method">The method name.</param>
    /// <param name="parameters">A JSON object or array, or <see langword="null"/> to omit <c>params</c>.</param>
    /// <param name="cancellationToken">Stops waiting for the response. The stream stays usable.</param>
    /// <returns>The <c>result</c> member, detached from the response.</returns>
    /// <exception cref="JsonRpcErrorException">The backend returned an error.</exception>
    /// <exception cref="TransportException">The transport failed or the request is over the local limit.</exception>
    /// <exception cref="JsonRpcProtocolException">The backend broke the protocol.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<JsonNode?> InvokeAsync(string method, JsonNode? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        if (parameters is not null and not JsonObject and not JsonArray)
        {
            throw new ArgumentException("JSON-RPC params must be an object or an array.", nameof(parameters));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        long id;
        lock (_lock)
        {
            if (_fault is not null)
            {
                throw _fault;
            }

            id = ++_lastId;
            _pending.Add(id, completion);
        }

        try
        {
            await _transport.SendAsync(Serialize(id, method, parameters), cancellationToken).ConfigureAwait(false);
        }
        catch when (completion.Task.IsCompleted)
        {
            // The connection faulted while the frame was being written; report that fault.
            return await completion.Task.ConfigureAwait(false);
        }
        catch
        {
            // Nothing or a failed frame was written; no response is expected.
            lock (_lock)
            {
                _pending.Remove(id);
            }

            throw;
        }

        using (cancellationToken.Register(() => Cancel(id, cancellationToken)))
        {
            return await completion.Task.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Closes the connection and its transport. Pending calls fail with a <see cref="TransportException"/>.
    /// </summary>
    /// <returns>A task that completes when the connection is closed.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        Fault(new TransportException(TransportFailure.Closed, "The connection was closed."));
        await _shutdown.CancelAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
        await _readLoop.WaitAsync(_shutdownWait).ContinueWith(static _ => { }, TaskScheduler.Default).ConfigureAwait(false);
        _shutdown.Dispose();
    }

    private void Cancel(long id, CancellationToken cancellationToken)
    {
        TaskCompletionSource<JsonNode?>? completion;
        lock (_lock)
        {
            if (!_pending.Remove(id, out completion))
            {
                return;
            }

            _cancelled.Add(id);
        }

        completion.TrySetCanceled(cancellationToken);
    }

    private async Task ReadLoopAsync()
    {
        while (true)
        {
            byte[] frame;
            try
            {
                frame = await _transport.ReceiveAsync(_shutdown.Token).ConfigureAwait(false);
            }
            catch (TransportException ex)
            {
                Fault(ex);
                return;
            }
            catch (OperationCanceledException)
            {
                Fault(new TransportException(TransportFailure.Closed, "The connection was closed."));
                return;
            }
            catch (Exception ex)
            {
                // Never leave a call waiting on a dead read loop.
                Fault(new TransportException(TransportFailure.IOError, "Reading from the backend failed.", innerException: ex));
                await _transport.DisposeAsync().ConfigureAwait(false);
                return;
            }

            try
            {
                Dispatch(frame);
            }
            catch (Exception ex)
            {
                Fault(ex as JsonRpcProtocolException ?? new JsonRpcProtocolException("The backend sent a message the client could not process.", ex));
                await _transport.DisposeAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    private void Dispatch(byte[] frame)
    {
        JsonObject message;
        try
        {
            message = StrictJson.ParseObject(frame, frame.Length);
        }
        catch (JsonException ex)
        {
            throw new JsonRpcProtocolException("The backend sent a message that is not a strict JSON object.", ex);
        }

        if (!message.TryGetPropertyValue("jsonrpc", out var version) || !IsString(version, out var versionText) || versionText != "2.0")
        {
            throw new JsonRpcProtocolException("The backend sent a message without \"jsonrpc\": \"2.0\".");
        }

        if (message.ContainsKey("method"))
        {
            throw new JsonRpcProtocolException("The backend sent a request or notification; CSP clients accept only responses.");
        }

        var hasResult = message.TryGetPropertyValue("result", out var result);
        var hasError = message.TryGetPropertyValue("error", out var error);
        if (hasResult == hasError)
        {
            throw new JsonRpcProtocolException("A response must have exactly one of \"result\" and \"error\".");
        }

        if (!message.TryGetPropertyValue("id", out var idNode))
        {
            throw new JsonRpcProtocolException("A response has no \"id\".");
        }

        // Validate the whole message before it can complete a call.
        var rpcError = hasError ? ParseError(message, error) : null;
        if (idNode is null)
        {
            if (rpcError is null)
            {
                throw new JsonRpcProtocolException("A success response has a null \"id\".");
            }

            // The backend could not read a request ID; the rejection applies to every waiting call.
            FailPending(rpcError);
            return;
        }

        if (!TryGetId(idNode, out var id))
        {
            throw new JsonRpcProtocolException("A response has an \"id\" this client never sent.");
        }

        TaskCompletionSource<JsonNode?>? completion;
        lock (_lock)
        {
            if (!_pending.Remove(id, out completion))
            {
                if (_cancelled.Remove(id))
                {
                    return;
                }

                throw new JsonRpcProtocolException(id <= _lastId
                    ? $"The backend sent a second response for request {id}."
                    : "A response has an \"id\" this client never sent.");
            }
        }

        if (rpcError is not null)
        {
            completion.TrySetException(rpcError);
        }
        else
        {
            message.Remove("result");
            completion.TrySetResult(result);
        }
    }

    private static JsonRpcErrorException ParseError(JsonObject message, JsonNode? error)
    {
        if (error is not JsonObject errorObject
            || !errorObject.TryGetPropertyValue("code", out var codeNode)
            || !TryGetInteger(codeNode, out var code)
            || code is < int.MinValue or > int.MaxValue
            || !errorObject.TryGetPropertyValue("message", out var messageNode)
            || !IsString(messageNode, out var text))
        {
            throw new JsonRpcProtocolException("A response has an invalid \"error\" object.");
        }

        errorObject.TryGetPropertyValue("data", out var data);
        errorObject.Remove("data");
        message.Remove("error");
        return JsonRpcErrorException.Create((int)code, text, data);
    }

    private void FailPending(Exception exception)
    {
        List<TaskCompletionSource<JsonNode?>> waiting;
        lock (_lock)
        {
            waiting = [.. _pending.Values];
            _pending.Clear();
        }

        foreach (var completion in waiting)
        {
            completion.TrySetException(exception);
        }
    }

    private void Fault(Exception exception)
    {
        List<TaskCompletionSource<JsonNode?>> waiting;
        lock (_lock)
        {
            _fault ??= exception;
            exception = _fault;
            waiting = [.. _pending.Values];
            _pending.Clear();
        }

        foreach (var completion in waiting)
        {
            completion.TrySetException(exception);
        }
    }

    private static bool TryGetId(JsonNode node, out long id)
    {
        id = 0;
        return TryGetInteger(node, out var value) && value > 0 && (id = value) > 0;
    }

    private static bool TryGetInteger(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue jsonValue
            && jsonValue.GetValueKind() == JsonValueKind.Number
            && jsonValue.TryGetValue<JsonElement>(out var element)
            && long.TryParse(element.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsString(JsonNode? node, out string text)
    {
        text = string.Empty;
        if (node is JsonValue jsonValue && jsonValue.GetValueKind() == JsonValueKind.String)
        {
            text = jsonValue.GetValue<string>();
            return true;
        }

        return false;
    }

    private static byte[] Serialize(long id, string method, JsonNode? parameters)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, _writerOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteNumber("id", id);
            writer.WriteString("method", method);
            if (parameters is not null)
            {
                writer.WritePropertyName("params");
                parameters.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }
}
