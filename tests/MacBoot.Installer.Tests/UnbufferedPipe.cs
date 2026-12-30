namespace MacBoot.Installer.Tests;

/// <summary>
/// Both ends of a one-way pipe without a buffer. MacBoot's pipe on Windows is one, so whoever writes waits until the other side
/// has read everything. Source: https://learn.microsoft.com/windows/win32/api/namedpipeapi/nf-namedpipeapi-createnamedpipew
/// </summary>
internal sealed class UnbufferedPipe : Stream
{
    private readonly Lock _oneWriter = new();
    private readonly object _change = new();
    private ReadOnlyMemory<byte> _unread;
    private bool _closed;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush()
    {
        // Whatever was written has been read already.
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (_change)
        {
            while (_unread.IsEmpty && !_closed)
            {
                Monitor.Wait(_change);
            }

            var read = Math.Min(count, _unread.Length);
            _unread[..read].CopyTo(buffer.AsMemory(offset));
            _unread = _unread[read..];
            Monitor.PulseAll(_change);
            return read;
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        lock (_oneWriter)
        {
            lock (_change)
            {
                if (_closed)
                {
                    throw new IOException("The pipe is closed.");
                }

                _unread = buffer.AsSpan(offset, count).ToArray();
                Monitor.PulseAll(_change);
                while (!_unread.IsEmpty && !_closed)
                {
                    Monitor.Wait(_change);
                }

                if (!_unread.IsEmpty)
                {
                    throw new IOException("The pipe was closed before everything was read.");
                }
            }
        }
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        lock (_change)
        {
            _closed = true;
            Monitor.PulseAll(_change);
        }

        base.Dispose(disposing);
    }
}
