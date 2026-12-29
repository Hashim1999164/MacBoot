using MacBoot.Core;
using Microsoft.Win32.SafeHandles;

namespace MacBoot.Lab;

/// <summary>
/// A file that stands in for a USB drive: the same bytes, in an ordinary file. Parts that were never written take no
/// space. It refuses anything that isn't an ordinary file, so it can never touch a real drive.
/// </summary>
internal sealed class ImageFile : BlockDevice
{
    private readonly SafeFileHandle _file;

    private ImageFile(SafeFileHandle file, long length) => (_file, Length) = (file, length);

    public override long Length { get; }

    public override int SectorSize => 512;

    /// <summary>Creates a new file. It never replaces an existing one.</summary>
    public static ImageFile Create(string path, long length)
    {
        CheckIsNoDevice(path);
        var file = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite);
        RandomAccess.SetLength(file, length);
        return new ImageFile(file, length);
    }

    public static ImageFile OpenForReading(string path)
    {
        CheckIsNoDevice(path);
        var file = File.OpenHandle(path);
        return new ImageFile(file, RandomAccess.GetLength(file));
    }

    public override void Flush() => RandomAccess.FlushToDisk(_file);

    protected override void ReadCore(long offset, Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var count = RandomAccess.Read(_file, buffer, offset);
            if (count == 0)
            {
                throw new EndOfStreamException();
            }

            offset += count;
            buffer = buffer[count..];
        }
    }

    protected override void WriteCore(long offset, ReadOnlySpan<byte> data) => RandomAccess.Write(_file, data, offset);

    protected override void Dispose(bool disposing)
    {
        _file.Dispose();
        base.Dispose(disposing);
    }

    private static void CheckIsNoDevice(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith("/dev/", StringComparison.OrdinalIgnoreCase) || full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new ArgumentException("This tool works on image files only, never on drives.");
        }
    }
}
