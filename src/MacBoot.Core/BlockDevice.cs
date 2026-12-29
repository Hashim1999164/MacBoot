namespace MacBoot.Core;

/// <summary>Something that can be read and written in whole sectors: a USB drive, or an image file in tests.</summary>
public abstract class BlockDevice : ByteSource
{
    /// <summary>Logical sector size in bytes: 512 on almost every USB drive, 4096 on a few.</summary>
    public abstract int SectorSize { get; }

    /// <summary>Writes whole sectors. Offset and length must be multiples of <see cref="SectorSize"/>.</summary>
    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        if (offset % SectorSize != 0 || data.Length % SectorSize != 0)
        {
            throw new ArgumentException($"A write of {data.Length} bytes at {offset} isn't aligned to {SectorSize}-byte sectors.");
        }

        if (offset < 0 || offset > Length || data.Length > Length - offset)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), $"A write of {data.Length} bytes at {offset} would run past the end.");
        }

        if (data.Length > 0)
        {
            WriteCore(offset, data);
        }
    }

    public void WriteZeros(long offset, long length, CancellationToken cancel = default)
    {
        var zeros = new byte[(int)Math.Min(length, 1 << 20)];
        for (long done = 0; done < length; done += zeros.Length)
        {
            cancel.ThrowIfCancellationRequested();
            Write(offset + done, zeros.AsSpan(0, (int)Math.Min(zeros.Length, length - done)));
        }
    }

    /// <summary>Returns once everything written so far has reached the device.</summary>
    public abstract void Flush();

    /// <summary>One partition of this device. Writes can't leave it.</summary>
    public BlockDevice Region(long offset, long length) => new RegionDevice(this, offset, length);

    protected abstract void WriteCore(long offset, ReadOnlySpan<byte> data);

    private sealed class RegionDevice : BlockDevice
    {
        private readonly BlockDevice _device;
        private readonly long _offset;

        public RegionDevice(BlockDevice device, long offset, long length)
        {
            if (offset < 0 || length < 0 || offset % device.SectorSize != 0 || length % device.SectorSize != 0
                || offset > device.Length || length > device.Length - offset)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), $"A {length}-byte region at {offset} doesn't fit the device.");
            }

            (_device, _offset, Length) = (device, offset, length);
        }

        public override long Length { get; }

        public override int SectorSize => _device.SectorSize;

        public override void Flush() => _device.Flush();

        protected override void ReadCore(long offset, Span<byte> buffer) => _device.ReadExactly(_offset + offset, buffer);

        protected override void WriteCore(long offset, ReadOnlySpan<byte> data) => _device.Write(_offset + offset, data);
    }
}
