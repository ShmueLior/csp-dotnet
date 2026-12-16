using System.Text;

namespace CraftSharingProtocol.Transport;

/// <summary>
/// A fixed-size ring that keeps the last bytes of a stream.
/// </summary>
internal sealed class StderrTail
{
    private readonly byte[] _ring;
    private readonly object _lock = new();
    private long _total;

    public StderrTail(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _ring = new byte[capacity];
    }

    public long TotalBytes
    {
        get
        {
            lock (_lock)
            {
                return _total;
            }
        }
    }

    public void Append(ReadOnlySpan<byte> data)
    {
        lock (_lock)
        {
            _total += data.Length;
            if (_ring.Length == 0)
            {
                return;
            }

            if (data.Length > _ring.Length)
            {
                data = data[^_ring.Length..];
            }

            var start = (int)((_total - data.Length) % _ring.Length);
            var first = Math.Min(data.Length, _ring.Length - start);
            data[..first].CopyTo(_ring.AsSpan(start));
            data[first..].CopyTo(_ring);
        }
    }

    public override string ToString()
    {
        lock (_lock)
        {
            var count = (int)Math.Min(_total, _ring.Length);
            if (count == 0)
            {
                return string.Empty;
            }

            var bytes = new byte[count];
            var start = (int)((_total - count) % _ring.Length);
            var first = Math.Min(count, _ring.Length - start);
            _ring.AsSpan(start, first).CopyTo(bytes);
            _ring.AsSpan(0, count - first).CopyTo(bytes.AsSpan(first));
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
