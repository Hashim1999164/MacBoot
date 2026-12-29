namespace MacBoot.Core;

/// <summary>Read-only bytes that can be read at any position, from any thread.</summary>
public abstract class ByteSource : IDisposable
{
    public abstract long Length { get; }

    /// <summary>Fills the whole buffer, or throws <see cref="EndOfStreamException"/>.</summary>
    public void ReadExactly(long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset > Length || buffer.Length > Length - offset)
        {
            throw new EndOfStreamException($"Tried to read {buffer.Length} bytes at {offset}, but only {Length} exist.");
        }

        if (buffer.Length > 0)
        {
            ReadCore(offset, buffer);
        }
    }

    public byte[] ReadBytes(long offset, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (offset < 0 || offset > Length || count > Length - offset)
        {
            // Checked before allocating, so a corrupt size can't make us reserve memory for data that isn't there.
            throw new EndOfStreamException($"Tried to read {count} bytes at {offset}, but only {Length} exist.");
        }

        var bytes = new byte[count];
        ReadExactly(offset, bytes);
        return bytes;
    }

    /// <summary>A window onto this source. Disposing the window leaves the source open.</summary>
    public ByteSource Slice(long offset, long length) => new SliceSource(this, offset, length);

    public Stream OpenStream() => new SourceStream(this);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected abstract void ReadCore(long offset, Span<byte> buffer);

    protected virtual void Dispose(bool disposing)
    {
    }

    private sealed class SliceSource : ByteSource
    {
        private readonly ByteSource _parent;
        private readonly long _offset;

        public SliceSource(ByteSource parent, long offset, long length)
        {
            if (offset < 0 || length < 0 || offset > parent.Length || length > parent.Length - offset)
            {
                throw new EndOfStreamException($"A {length}-byte part at {offset} doesn't fit in {parent.Length} bytes.");
            }

            (_parent, _offset, Length) = (parent, offset, length);
        }

        public override long Length { get; }

        protected override void ReadCore(long offset, Span<byte> buffer) => _parent.ReadExactly(_offset + offset, buffer);
    }

    private sealed class SourceStream(ByteSource source) : ReadOnlyStream
    {
        private long _position;

        public override bool CanSeek => true;

        public override long Length => source.Length;

        public override long Position
        {
            get => _position;
            set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, Math.Max(0, source.Length - _position));
            source.ReadExactly(Math.Min(_position, source.Length), buffer[..count]);
            _position += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => source.Length + offset,
        };
    }
}
