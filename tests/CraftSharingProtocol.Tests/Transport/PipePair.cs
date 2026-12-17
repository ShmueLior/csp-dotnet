using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Tests.Transport;

/// <summary>
/// An in-process backend: anonymous pipes for the client's stdin and stdout, driven by the test.
/// </summary>
internal sealed class PipePair : IAsyncDisposable
{
    private readonly AnonymousPipeServerStream _clientWrites = new(PipeDirection.Out);
    private readonly AnonymousPipeServerStream _serverWrites = new(PipeDirection.Out);
    private readonly AnonymousPipeClientStream _serverReads;
    private readonly AnonymousPipeClientStream _clientReads;
    private readonly StreamReader _requests;

    public PipePair(int maxMessageBytes = 1024)
    {
        _serverReads = new AnonymousPipeClientStream(PipeDirection.In, _clientWrites.ClientSafePipeHandle);
        _clientReads = new AnonymousPipeClientStream(PipeDirection.In, _serverWrites.ClientSafePipeHandle);
        ClientOutput = new CountingStream(_clientReads);
        _requests = new StreamReader(_serverReads, new UTF8Encoding(false));
        Transport = new StdioTransport(_clientWrites, ClientOutput, null, maxMessageBytes, 0);
    }

    public StdioTransport Transport { get; }

    /// <summary>The client's read side, counting the bytes the transport consumed.</summary>
    public CountingStream ClientOutput { get; }

    public async Task WriteAsync(string text)
    {
        await _serverWrites.WriteAsync(Encoding.UTF8.GetBytes(text));
        await _serverWrites.FlushAsync();
    }

    public async Task<JsonObject> ReadRequestAsync()
    {
        var line = await _requests.ReadLineAsync() ?? throw new EndOfStreamException();
        return JsonNode.Parse(line)!.AsObject();
    }

    public async Task<string?> ReadLineAsync() => await _requests.ReadLineAsync();

    public void CloseServerOutput() => _serverWrites.Dispose();

    public async ValueTask DisposeAsync()
    {
        _serverWrites.Dispose();
        _serverReads.Dispose();
        await Transport.DisposeAsync();
        _clientWrites.Dispose();
    }

    internal sealed class CountingStream(Stream inner) : Stream
    {
        private long _bytesRead;

        public long BytesRead => Interlocked.Read(ref _bytesRead);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken);
            Interlocked.Add(ref _bytesRead, read);
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
