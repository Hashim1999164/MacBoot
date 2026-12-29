using System.Collections.Concurrent;
using MacBoot.Core;

namespace MacBoot.TestKit;

/// <summary>A disk that exists only in memory. Untouched areas read as zeros and take no space.</summary>
public sealed class MemoryDevice(long length, int sectorSize = 512) : BlockDevice
{
    private const int PageSize = 1 << 16;
    private readonly ConcurrentDictionary<long, byte[]> _pages = new();
    private readonly ConcurrentQueue<(long Offset, int Length)> _writes = new();

    public override long Length { get; } = length;

    public override int SectorSize { get; } = sectorSize;

    /// <summary>Every write, in the order it happened.</summary>
    public IReadOnlyCollection<(long Offset, int Length)> Writes => _writes;

    /// <summary>Called before each write with the number of bytes written so far. It can throw to act like a failing drive.</summary>
    public Action<long>? BeforeWrite { get; set; }

    /// <summary>Changes what later reads see, to act like a drive that corrupts data.</summary>
    public void Corrupt(long offset, byte flip = 0xFF)
    {
        var page = _pages.GetOrAdd(offset / PageSize, _ => new byte[PageSize]);
        page[offset % PageSize] ^= flip;
    }

    public override void Flush()
    {
    }

    protected override void ReadCore(long offset, Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var inside = (int)(offset % PageSize);
            var part = buffer[..Math.Min(buffer.Length, PageSize - inside)];
            if (_pages.TryGetValue(offset / PageSize, out var page))
            {
                page.AsSpan(inside, part.Length).CopyTo(part);
            }
            else
            {
                part.Clear();
            }

            offset += part.Length;
            buffer = buffer[part.Length..];
        }
    }

    protected override void WriteCore(long offset, ReadOnlySpan<byte> data)
    {
        BeforeWrite?.Invoke(_writes.Sum(write => (long)write.Length));
        _writes.Enqueue((offset, data.Length));
        while (data.Length > 0)
        {
            var inside = (int)(offset % PageSize);
            var part = data[..Math.Min(data.Length, PageSize - inside)];
            part.CopyTo(_pages.GetOrAdd(offset / PageSize, _ => new byte[PageSize]).AsSpan(inside));
            offset += part.Length;
            data = data[part.Length..];
        }
    }
}
