using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace CraftSharingProtocol.Transport;

/// <summary>
/// Newline-framed messages over the standard streams of a backend process (protocol 2.2.1).
/// </summary>
/// <remarks>
/// Each message is one line of UTF-8 terminated by <c>\n</c>. The message limit includes the newline.
/// The reader never holds more than the limit and closes the transport on an oversized or unterminated frame.
/// Standard error is drained into a bounded tail and never parsed. Use one reader at a time.
/// </remarks>
public sealed class StdioTransport : IAsyncDisposable
{
    private const int InitialBufferBytes = 64 * 1024;
    private const int StderrChunkBytes = 4096;
    private static readonly TimeSpan _exitWait = TimeSpan.FromSeconds(2);

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly Process? _process;
    private readonly StderrTail _stderr;
    private readonly Task _stderrDrain;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly int _maxMessageBytes;
    private byte[] _buffer;
    private int _start;
    private int _end;
    private TransportException? _fault;
    private int _disposed;

    internal StdioTransport(Stream input, Stream output, Stream? error, int maxMessageBytes, int stderrTailBytes, Process? process = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMessageBytes, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(stderrTailBytes);
        _input = input;
        _output = output;
        _process = process;
        _maxMessageBytes = maxMessageBytes;
        _buffer = new byte[Math.Min(InitialBufferBytes, maxMessageBytes)];
        _stderr = new StderrTail(stderrTailBytes);
        _stderrDrain = error is null ? Task.CompletedTask : Task.Run(() => DrainAsync(error, _stderr));
    }

    /// <summary>The message limit in bytes, including the terminating newline.</summary>
    public int MaxMessageBytes => _maxMessageBytes;

    /// <summary>The backend exit code once the process has exited; otherwise <see langword="null"/>.</summary>
    public int? ExitCode
    {
        get
        {
            try
            {
                return _process is { HasExited: true } p ? p.ExitCode : null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }

    /// <summary>The last standard error bytes, decoded as UTF-8. Diagnostics only.</summary>
    public string StderrTail => _stderr.ToString();

    /// <summary>
    /// Starts the backend process.
    /// </summary>
    /// <param name="options">The command, arguments and limits.</param>
    /// <returns>The started transport.</returns>
    /// <exception cref="TransportException">The process could not be started.</exception>
    public static StdioTransport Start(StdioTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxMessageBytes, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(options.StderrTailBytes);

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var startInfo = new ProcessStartInfo(options.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };
        foreach (var argument in options.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (options.WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = options.WorkingDirectory;
        }

        foreach (var (name, value) in options.Environment)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("No process was started.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            process.Dispose();
            throw new TransportException(TransportFailure.StartFailed, "The backend process could not be started.", innerException: ex);
        }

        return new StdioTransport(
            process.StandardInput.BaseStream,
            process.StandardOutput.BaseStream,
            process.StandardError.BaseStream,
            options.MaxMessageBytes,
            options.StderrTailBytes,
            process);
    }

    /// <summary>
    /// Writes one message followed by a newline.
    /// </summary>
    /// <param name="message">The UTF-8 message, without a newline.</param>
    /// <param name="cancellationToken">Cancels only the wait for the write lock; a started frame is always written whole.</param>
    /// <returns>A task that completes when the frame is flushed.</returns>
    /// <exception cref="ArgumentException"><paramref name="message"/> contains a newline.</exception>
    /// <exception cref="TransportException">The message is over the limit, or the transport failed.</exception>
    public async ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        if (message.Length >= _maxMessageBytes)
        {
            throw new TransportException(
                TransportFailure.OutgoingMessageTooLarge,
                $"The message is {message.Length + 1} bytes with its newline, over the limit of {_maxMessageBytes}.");
        }

        if (message.Span.Contains((byte)'\n'))
        {
            throw new ArgumentException("A stdio message must not contain a newline.", nameof(message));
        }

        var frame = new byte[message.Length + 1];
        message.CopyTo(frame);
        frame[^1] = (byte)'\n';

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfFaulted();
            await _input.WriteAsync(frame, CancellationToken.None).ConfigureAwait(false);
            await _input.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw await FailAsync(TransportFailure.IOError, "Writing to the backend failed.", ex, kill: false).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Reads the next message.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read. Use it only to shut down: a cancelled read may leave a partial frame.</param>
    /// <returns>The message bytes without the newline.</returns>
    /// <exception cref="TransportException">The frame was oversized or unterminated, the output ended, or the transport failed.</exception>
    public async ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfFaulted();
        var scanned = 0;
        while (true)
        {
            var newline = Array.IndexOf(_buffer, (byte)'\n', _start + scanned, _end - _start - scanned);
            if (newline >= 0)
            {
                var frame = _buffer.AsSpan(_start, newline - _start).ToArray();
                _start = newline + 1;
                return frame;
            }

            scanned = _end - _start;

            // Holding the whole limit without a newline means the frame is at least limit + 1 bytes.
            if (scanned >= _maxMessageBytes)
            {
                throw await FailAsync(
                    TransportFailure.IncomingMessageTooLarge,
                    $"The backend sent a frame over the limit of {_maxMessageBytes} bytes.",
                    null,
                    kill: true).ConfigureAwait(false);
            }

            Compact();
            var read = await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                var exited = await WaitForExitAsync().ConfigureAwait(false);
                if (_end > _start)
                {
                    throw await FailAsync(TransportFailure.UnterminatedFrame, "The backend output ended inside a frame.", null, kill: true).ConfigureAwait(false);
                }

                throw exited
                    ? await FailAsync(TransportFailure.ProcessExited, "The backend process exited.", null, kill: false).ConfigureAwait(false)
                    : await FailAsync(TransportFailure.OutputClosed, "The backend closed its output.", null, kill: true).ConfigureAwait(false);
            }

            _end += read;
        }
    }

    /// <summary>
    /// Closes standard input, waits briefly for the backend to exit and then kills its process tree.
    /// </summary>
    /// <returns>A task that completes when the transport is closed.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        Interlocked.CompareExchange(ref _fault, new TransportException(TransportFailure.Closed, "The transport was closed."), null);
        TryDispose(_input);
        if (_process is not null)
        {
            if (!await WaitForExitAsync().ConfigureAwait(false))
            {
                TryKill();
                await WaitForExitAsync().ConfigureAwait(false);
            }
        }

        TryDispose(_output);
        await _stderrDrain.WaitAsync(_exitWait).ContinueWith(static _ => { }, TaskScheduler.Default).ConfigureAwait(false);
        _process?.Dispose();
    }

    private void Compact()
    {
        if (_start > 0)
        {
            Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
            _end -= _start;
            _start = 0;
        }

        if (_end == _buffer.Length && _buffer.Length < _maxMessageBytes)
        {
            Array.Resize(ref _buffer, (int)Math.Min((long)_buffer.Length * 2, _maxMessageBytes));
        }
    }

    private async ValueTask<int> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Never request more than the limit allows for the current frame.
            return await _output.ReadAsync(_buffer.AsMemory(_end, _buffer.Length - _end), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw await FailAsync(TransportFailure.IOError, "Reading from the backend failed.", ex, kill: true).ConfigureAwait(false);
        }
    }

    private void ThrowIfFaulted()
    {
        if (Volatile.Read(ref _fault) is { } fault)
        {
            throw fault;
        }
    }

    private async Task<TransportException> FailAsync(TransportFailure reason, string message, Exception? inner, bool kill)
    {
        if (Volatile.Read(ref _fault) is { } existing)
        {
            return existing;
        }

        TryDispose(_input);
        if (_process is not null)
        {
            if (kill || !await WaitForExitAsync().ConfigureAwait(false))
            {
                TryKill();
            }

            await WaitForExitAsync().ConfigureAwait(false);
            await _stderrDrain.WaitAsync(_exitWait).ContinueWith(static _ => { }, TaskScheduler.Default).ConfigureAwait(false);
        }

        var exitCode = ExitCode;
        if (reason == TransportFailure.IOError && exitCode is not null)
        {
            reason = TransportFailure.ProcessExited;
            message = "The backend process exited.";
        }

        var exception = new TransportException(reason, message, exitCode, _stderr.ToString(), inner);
        return Interlocked.CompareExchange(ref _fault, exception, null) ?? exception;
    }

    private async Task<bool> WaitForExitAsync()
    {
        if (_process is null)
        {
            return false;
        }

        try
        {
            using var timeout = new CancellationTokenSource(_exitWait);
            await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void TryKill()
    {
        try
        {
            _process?.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited or not ours to kill.
        }
    }

    private static void TryDispose(Stream stream)
    {
        try
        {
            stream.Dispose();
        }
        catch (IOException)
        {
            // A broken pipe on close is expected when the backend is gone.
        }
    }

    private static async Task DrainAsync(Stream error, StderrTail tail)
    {
        var chunk = new byte[StderrChunkBytes];
        try
        {
            int read;
            while ((read = await error.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                tail.Append(chunk.AsSpan(0, read));
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The stream closed; the tail keeps what was read.
        }
    }
}
